using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Dapper;
using LandBase.Platform.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.IntegrationTests;

/// <summary>
/// LandCore audit – Agent 09 (architecture &amp; database, ADR-120). Cross-module checks on the real API and SQL Server:
/// <list type="bullet">
/// <item>T-A09-01 idempotency: the same Idempotency-Key replays the stored answer without a second effect; another body ⇒ IDEMPOTENCY_KEY_REUSED;
///       two concurrent sends of one key ⇒ one effect;</item>
/// <item>T-A09-02 tenant isolation: every parameterless GET endpoint, called by a fully-privileged user of tenant B, never returns tenant A's data;
///       ids of tenant A are "not found" for tenant B (read and write); no endpoint answers 500 to a fully-privileged user (smoke for SQL defects
///       such as a missing space before WHERE);</item>
/// <item>T-A09-03 legal-entity scoping: a header outside the user's memberships is refused; rows of another legal entity are invisible;</item>
/// <item>T-A09-04 two sales people hold the same unit at the same instant ⇒ exactly one hold; two cashiers allocate two receipts to the same
///       installment at the same instant ⇒ never over-allocated, and the loser gets a business answer (4xx), never a 500.</item>
/// </list>
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class AuditPlatformTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;
    private static string Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7)).ToString("yyyy-MM-dd");
    private static string NewKey() => "a09-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();

    // ====================================================================================================== T-A09-01
    [SkippableFact]
    public async Task AuditPlatform_idempotency_key_replays_without_a_second_effect_and_refuses_another_body()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var admin = t.Admin;
        var body = new { code = "IDEM_ROLE", name = "Vai trò thử chống gửi trùng", permissions = new[] { "core.rule.view" } };

        admin.IdempotencyKey = NewKey();
        var first = await TenantScenario.Ok(admin.Post("/api/v1/core/roles", body), Created);
        var replay = await admin.Post("/api/v1/core/roles", body);
        // Same key + same request ⇒ the stored answer (same id), not a second role and not ROLE_CODE_DUPLICATE.
        Assert.Equal(Created, replay.Status);
        Assert.Equal(first.Id, replay.Id);
        Assert.Equal(1, await CountRolesAsync(t.Code, "IDEM_ROLE"));

        // Same key + different request ⇒ refused, nothing created.
        var reused = await admin.Post("/api/v1/core/roles", body with { code = "IDEM_ROLE_2" });
        Assert.Equal("IDEMPOTENCY_KEY_REUSED", reused.ErrorCode);
        Assert.Equal(0, await CountRolesAsync(t.Code, "IDEM_ROLE_2"));

        // A business error releases the key: the corrected retry with the same key is executed.
        admin.IdempotencyKey = NewKey();
        var bad = await admin.Post("/api/v1/core/roles", new { code = "IDEM_BAD", name = "x", permissions = new[] { "no.such.permission" } });
        Assert.True((int)bad.Status is >= 400 and < 500, bad.ToString());
        var fixedRetry = await admin.Post("/api/v1/core/roles", new { code = "IDEM_BAD", name = "x", permissions = new[] { "core.rule.view" } });
        Assert.Equal(Created, fixedRetry.Status);

        // Two concurrent sends with one key (double click / network retry): one role at most, the other answer is IN_PROGRESS or the replay.
        var key = NewKey();
        var a = new ApiUser(Api.CreateClient()) { AccessToken = admin.AccessToken, IdempotencyKey = key };
        var b = new ApiUser(Api.CreateClient()) { AccessToken = admin.AccessToken, IdempotencyKey = key };
        var race = await Task.WhenAll(a.Post("/api/v1/core/roles", body with { code = "IDEM_RACE" }), b.Post("/api/v1/core/roles", body with { code = "IDEM_RACE" }));
        Assert.Contains(race, r => r.Status == Created);
        Assert.All(race, r => Assert.True(r.Status == Created || r.ErrorCode == "IDEMPOTENCY_IN_PROGRESS", r.ToString()));
        Assert.Equal(1, await CountRolesAsync(t.Code, "IDEM_RACE"));

        // The key is per user: the second administrator may use the same key for its own request.
        t.Admin2.IdempotencyKey = key;
        var other = await t.Admin2.Post("/api/v1/core/roles", body with { code = "IDEM_OTHER_USER" });
        Assert.Equal(Created, other.Status);
        Assert.NotEqual(race.First(r => r.Status == Created).Id, other.Id);
    }

    private async Task<int> CountRolesAsync(string tenantCode, string roleCode)
    {
        var tenantId = await TenantIdAsync(tenantCode);
        return await db.AsTenantAdminAsync(tenantId, [], c => c.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.Role WHERE RoleCode = @roleCode AND IsDeleted = 0", new { roleCode }));
    }

    // ====================================================================================================== T-A09-02
    [SkippableFact]
    public async Task AuditPlatform_tenant_B_never_sees_tenant_A_data_through_any_list_endpoint_and_no_endpoint_answers_500()
    {
        Skip.IfNot(db.Available, Skip_);
        var marker = "AUDITMARK" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4));
        var a = await TenantScenario.CreateAsync(db, Api);
        var b = await TenantScenario.CreateAsync(db, Api);
        var superA = await SuperUserAsync(a, "supera");
        var superB = await SuperUserAsync(b, "superb");

        // Tenant A data carrying the marker in several modules: legal entity, role, user, project, subdivision.
        var leA = (await TenantScenario.Ok(a.Admin.Post("/api/v1/core/legal-entities", new { code = "LEM", legalName = marker + " Công ty dự án",
            entityType = "PROJECT_COMPANY" }), Created)).Id;
        await TenantScenario.Ok(a.Admin.Post("/api/v1/core/roles", new { code = "MARK_ROLE", name = marker + " vai trò", permissions = new[] { "core.rule.view" } }), Created);
        await TenantScenario.Ok(a.Admin.Post("/api/v1/core/users", new { userName = "markuser", email = "markuser@example.test", fullName = marker + " người dùng",
            initialPassword = TenantScenario.Password, legalEntityIds = new[] { a.LegalEntityId }, defaultLegalEntityId = a.LegalEntityId }), Created);
        var projectA = (await TenantScenario.Ok(superA.Post("/api/v1/prj/projects", new { projectCode = "MARK", projectName = marker + " dự án",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        await TenantScenario.Ok(superA.Post($"/api/v1/prj/projects/{projectA}/subdivisions", new { subdivisionCode = "MK1", subdivisionName = marker + " tháp",
            subdivisionType = "TOWER" }), Created);

        var endpoints = ParameterlessGetEndpoints();
        Assert.True(endpoints.Count > 100, $"only {endpoints.Count} GET endpoints found");

        // Positive control: tenant A itself sees its marker in the project list (so the scan below can find a leak).
        Assert.Contains(marker, (await TenantScenario.Ok(superA.Get("/api/v1/prj/projects"), Ok)).Body.GetRawText());

        var errorsA = new List<string>();
        var errorsB = new List<string>();
        var leaks = new List<string>();
        foreach (var path in endpoints)
        {
            var (statusA, _) = await RawGetAsync(superA, path);
            if ((int)statusA >= 500) errorsA.Add($"{(int)statusA} {path}");
            var (statusB, textB) = await RawGetAsync(superB, path);
            if ((int)statusB >= 500) errorsB.Add($"{(int)statusB} {path}");
            if (textB.Contains(marker, StringComparison.Ordinal)) leaks.Add(path);
        }
        Assert.True(leaks.Count == 0, "Tenant A data visible to tenant B through: " + string.Join(", ", leaks));
        Assert.True(errorsA.Count == 0 && errorsB.Count == 0, "5xx answers: " + string.Join("; ", errorsA.Concat(errorsB)));

        // Ids of tenant A are unknown to tenant B, for reading and for writing under them (cross-tenant references).
        Assert.Equal(HttpStatusCode.NotFound, (await superB.Get($"/api/v1/prj/projects/{projectA}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Admin.Get($"/api/v1/core/legal-entities/{leA}")).Status);
        var write = await superB.Post($"/api/v1/prj/projects/{projectA}/subdivisions", new { subdivisionCode = "XX", subdivisionName = "chèn chéo tenant",
            subdivisionType = "TOWER" });
        Assert.Equal(HttpStatusCode.NotFound, write.Status);
        var tenantA = await TenantIdAsync(a.Code);
        Assert.Equal(0, await db.AsTenantAdminAsync(tenantA, [a.LegalEntityId], c => c.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM prj.Subdivision WHERE ProjectId = @projectA AND SubdivisionCode = 'XX'", new { projectA })));
        // A header naming tenant A's legal entity is refused for tenant B (not a membership).
        superB.LegalEntityHeader = a.LegalEntityId.ToString();
        Assert.Equal("LEGAL_ENTITY_FORBIDDEN", (await superB.Get("/api/v1/prj/projects")).ErrorCode);
    }

    /// <summary>GET routes without route parameters (lists, dashboards, settings); the notification stream (server-sent events) is left out.</summary>
    private List<string> ParameterlessGetEndpoints() =>
        Api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Contains("GET") == true)
            .Where(e => e.RoutePattern.Parameters.Count == 0)
            .Select(e => "/" + e.RoutePattern.RawText!.TrimStart('/'))
            .Where(p => p.StartsWith("/api/", StringComparison.Ordinal) && !p.EndsWith("/stream", StringComparison.Ordinal))
            .Distinct().Order(StringComparer.Ordinal).ToList();

    private async Task<(HttpStatusCode Status, string Text)> RawGetAsync(ApiUser user, string path)
    {
        using var http = Api.CreateClient();
        http.Timeout = TimeSpan.FromSeconds(60);
        using var req = new HttpRequestMessage(HttpMethod.Get, path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
        if (user.LegalEntityHeader is not null) req.Headers.Add("X-Legal-Entity-Id", user.LegalEntityHeader);
        using var res = await http.SendAsync(req);
        return (res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    /// <summary>A user holding every permission open to internal users (critical ones approved by the second administrator), stepped up.</summary>
    private async Task<ApiUser> SuperUserAsync(TenantScenario t, string name)
    {
        var catalogue = await TenantScenario.Ok(t.Admin.Get("/api/v1/core/permissions"), Ok);
        var codes = catalogue.Data.EnumerateArray()
            .Where(p => p.GetProperty("allowedUserTypes").GetString()!.Split(',').Contains("INTERNAL"))
            .Select(p => p.GetProperty("permissionCode").GetString()!).ToArray();
        var role = (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code = "AUDIT_ALL", name = "Kiểm toán – mọi quyền", permissions = codes }),
            Created)).Id;
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
            new { roleId = role, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        await u.StepUp(TenantScenario.NewPassword);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        return u;
    }

    // ====================================================================================================== T-A09-03
    [SkippableFact]
    public async Task AuditPlatform_legal_entity_context_limits_rows_and_refuses_foreign_headers()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var le2 = (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/legal-entities", new { code = "LE2", legalName = "Công ty dự án 2",
            entityType = "PROJECT_COMPANY" }), Created)).Id;
        var role = (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code = "PRJ", name = "Dự án",
            permissions = new[] { "prj.project.view", "prj.project.create" } }), Created)).Id;

        long? groupRole = null;
        async Task<ApiUser> UserAsync(string name, long[] les, bool groupView = false)
        {
            if (groupView) groupRole ??= (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code = "PRJ_GROUP", name = "Dự án – xem gộp",
                permissions = new[] { "prj.project.view", "core.legalentity.group_view" } }), Created)).Id;
            var r = await t.Admin.Post("/api/v1/core/users", new { userName = name, email = name + "@example.test", fullName = name,
                initialPassword = TenantScenario.Password, legalEntityIds = les, defaultLegalEntityId = les[0] });
            Assert.True(r.Status == Created, r.ToString());
            await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{r.Id}/role-assignments",
                new { roleId = groupView ? groupRole!.Value : role, scope = new { v = 1, legalEntityIds = les } }), Created);
            await t.ApproveAllPendingAsync(t.Admin2);
            return await t.SignInAsync(Api, name);
        }
        var both = await UserAsync("both", [t.LegalEntityId, le2]);
        var only1 = await UserAsync("only1", [t.LegalEntityId]);

        both.LegalEntityHeader = le2.ToString();
        var p2 = (await TenantScenario.Ok(both.Post("/api/v1/prj/projects", new { projectCode = "P2", projectName = "Dự án pháp nhân 2",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        both.LegalEntityHeader = t.LegalEntityId.ToString();
        var p1 = (await TenantScenario.Ok(both.Post("/api/v1/prj/projects", new { projectCode = "P1", projectName = "Dự án pháp nhân 1",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;

        only1.LegalEntityHeader = le2.ToString();
        Assert.Equal("LEGAL_ENTITY_FORBIDDEN", (await only1.Get("/api/v1/prj/projects")).ErrorCode);
        only1.LegalEntityHeader = null; // no header: the default legal entity (LE1)
        var ids = await ProjectIdsAsync(only1);
        Assert.Contains(p1, ids);
        Assert.DoesNotContain(p2, ids);
        Assert.Equal(HttpStatusCode.NotFound, (await only1.Get($"/api/v1/prj/projects/{p2}")).Status);
        // A write into another legal entity than the context is impossible: the project is created in the header's legal entity only.
        only1.LegalEntityHeader = le2.ToString();
        Assert.Equal("LEGAL_ENTITY_FORBIDDEN", (await only1.Post("/api/v1/prj/projects", new { projectCode = "PX", projectName = "x",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" })).ErrorCode);

        // A member of both: one legal entity per request (default without header); "ALL" needs core.legalentity.group_view.
        both.LegalEntityHeader = null;
        Assert.DoesNotContain(p2, await ProjectIdsAsync(both));
        both.LegalEntityHeader = le2.ToString();
        var only2 = await ProjectIdsAsync(both);
        Assert.Contains(p2, only2);
        Assert.DoesNotContain(p1, only2);
        both.LegalEntityHeader = "ALL";
        Assert.Equal("LEGAL_ENTITY_FORBIDDEN", (await both.Get("/api/v1/prj/projects")).ErrorCode);
        var group = await UserAsync("group", [t.LegalEntityId, le2], groupView: true);
        group.LegalEntityHeader = "ALL";
        var all = await ProjectIdsAsync(group);
        Assert.Contains(p1, all);
        Assert.Contains(p2, all);
        // "ALL" is for reading only.
        Assert.Equal("LEGAL_ENTITY_REQUIRED", (await group.Post("/api/v1/prj/projects", new { projectCode = "PY", projectName = "y",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" })).ErrorCode);
    }

    private static async Task<List<long>> ProjectIdsAsync(ApiUser u) =>
        (await TenantScenario.Ok(u.Get("/api/v1/prj/projects"), Ok)).Data.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).ToList();

    // ====================================================================================================== T-A09-04
    [SkippableFact]
    public async Task AuditPlatform_concurrent_holds_and_concurrent_receipt_allocations_never_double_book_or_over_allocate()
    {
        Skip.IfNot(db.Available, Skip_);
        var s = await SalesArrangeAsync(3);

        // ---------------------------------------------------------------- two sales people, same unit, same instant: exactly one hold (3 rounds)
        var winners = new List<(long TransactionId, long PropertyId)>();
        foreach (var unit in s.Units)
        {
            var race = await Task.WhenAll(s.Sales1.Post("/api/v1/sal/holds", new { propertyId = unit, customerId = s.Cust1 }),
                s.Sales2.Post("/api/v1/sal/holds", new { propertyId = unit, customerId = s.Cust2 }));
            var won = Assert.Single(race, r => r.Status == Created);
            var lost = Assert.Single(race, r => r.Status != Created);
            Assert.Equal((HttpStatusCode.Conflict, "SAL_PROPERTY_NOT_AVAILABLE"), (lost.Status, lost.ErrorCode));
            winners.Add((won.Data.GetProperty("transactionId").GetInt64(), unit));
        }
        var activePerUnit = await db.AsTenantAdminAsync(s.TenantId, [s.T.LegalEntityId], c => c.QueryAsync<(long PropertyId, int N)>(
            "SELECT PropertyId, COUNT(*) FROM sal.[Transaction] WHERE PropertyId IN @units AND IsActive = 1 AND IsDeleted = 0 GROUP BY PropertyId",
            new { units = s.Units }));
        Assert.All(activePerUnit, x => Assert.Equal(1, x.N));
        Assert.Equal(s.Units.Count, activePerUnit.Count());

        // ---------------------------------------------------------------- two cashiers, two receipts, one installment, same instant
        var (txId, _) = winners[0];
        var seeded = await SeedScheduleAndReceiptsAsync(s, txId, installmentAmount: 100_000_000m, receiptAmount: 100_000_000m);
        var alloc = await Task.WhenAll(
            s.Cashier1.Post($"/api/v1/pay/receipts/{seeded.Receipt1}/allocations", new { lines = new[] { new { installmentId = seeded.InstallmentId, amount = 100_000_000m } } }),
            s.Cashier2.Post($"/api/v1/pay/receipts/{seeded.Receipt2}/allocations", new { lines = new[] { new { installmentId = seeded.InstallmentId, amount = 100_000_000m } } }));
        Assert.Single(alloc, r => r.Status == Ok);
        var loser = Assert.Single(alloc, r => r.Status != Ok);
        // The loser is told why (business code), never an internal error: the installment is already paid in full ("not open") or the
        // amount exceeds what is left – from the application pre-check or from the database guard (ADR-120), depending on the interleaving.
        Assert.True((int)loser.Status is >= 400 and < 500, loser.ToString());
        Assert.Contains(loser.ErrorCode, new[] { "COL_ALLOCATION_EXCEEDS", "COL_ALLOCATION_INVALID" });
        var (paid, due, allocated) = await db.AsTenantAdminAsync(s.TenantId, [s.T.LegalEntityId], async c => (
            await c.ExecuteScalarAsync<decimal>("SELECT AmountPaid FROM col.Installment WHERE Id = @InstallmentId", new { seeded.InstallmentId }),
            await c.ExecuteScalarAsync<decimal>("SELECT AmountDue FROM col.Installment WHERE Id = @InstallmentId", new { seeded.InstallmentId }),
            await c.ExecuteScalarAsync<decimal>("SELECT SUM(AllocatedAmount) FROM pay.ReceiptVoucher WHERE Id IN (@Receipt1, @Receipt2)",
                new { seeded.Receipt1, seeded.Receipt2 })));
        Assert.Equal(due, paid);
        Assert.Equal(100_000_000m, allocated);

        // Partial amounts racing: 60 + 60 against an outstanding of 100 ⇒ one succeeds, nothing exceeds.
        var seeded2 = await SeedScheduleAndReceiptsAsync(s, winners[1].TransactionId, installmentAmount: 100_000_000m, receiptAmount: 60_000_000m);
        var alloc2 = await Task.WhenAll(
            s.Cashier1.Post($"/api/v1/pay/receipts/{seeded2.Receipt1}/allocations", new { lines = new[] { new { installmentId = seeded2.InstallmentId, amount = 60_000_000m } } }),
            s.Cashier2.Post($"/api/v1/pay/receipts/{seeded2.Receipt2}/allocations", new { lines = new[] { new { installmentId = seeded2.InstallmentId, amount = 60_000_000m } } }));
        Assert.Single(alloc2, r => r.Status == Ok);
        Assert.Equal("COL_ALLOCATION_EXCEEDS", Assert.Single(alloc2, r => r.Status != Ok).ErrorCode);
        var paid2 = await db.AsTenantAdminAsync(s.TenantId, [s.T.LegalEntityId], c => c.ExecuteScalarAsync<decimal>(
            "SELECT AmountPaid FROM col.Installment WHERE Id = @InstallmentId", new { seeded2.InstallmentId }));
        Assert.Equal(60_000_000m, paid2);
    }

    /// <summary>ADR-120 mapping on real SQL Server errors (the race above may or may not hit the database guard in a given run).</summary>
    [SkippableFact]
    public async Task AuditPlatform_database_guard_errors_map_to_business_answers_and_others_stay_internal()
    {
        Skip.IfNot(db.Available, Skip_);
        await using var c = new SqlConnection(db.AdminDbConnectionString);
        await c.OpenAsync();
        async Task<Exception> Fail(string sql)
        {
            try { await c.ExecuteAsync(sql); }
            catch (SqlException e) { return e; }
            throw new Xunit.Sdk.XunitException("no error: " + sql);
        }
        var thrown = LandBase.Platform.Data.SqlErrorTranslator.Translate(await Fail("THROW 51094, 'COL_ALLOCATION_EXCEEDS: more than the installment outstanding.', 1;"));
        Assert.Equal(("COL_ALLOCATION_EXCEEDS", 422), (thrown!.Code, thrown.StatusCode));
        Assert.DoesNotContain("installment outstanding", thrown.Message);   // the database text is never echoed
        var unique = LandBase.Platform.Data.SqlErrorTranslator.Translate(await Fail(
            "CREATE TABLE #u (k int PRIMARY KEY); INSERT #u VALUES (1); INSERT #u VALUES (1);"));
        Assert.Equal(("CONFLICT", 409), (unique!.Code, unique.StatusCode));
        // Wrapped (e.g. by a handler) is still found; an uncoded THROW, a check/FK violation and non-database errors stay 500.
        Assert.NotNull(LandBase.Platform.Data.SqlErrorTranslator.Translate(new InvalidOperationException("wrap", await Fail("THROW 51094, 'COL_X: y', 1;"))));
        Assert.Null(LandBase.Platform.Data.SqlErrorTranslator.Translate(await Fail("THROW 51000, 'no code here', 1;")));
        Assert.Null(LandBase.Platform.Data.SqlErrorTranslator.Translate(await Fail(
            "CREATE TABLE #c (v int CHECK (v > 0)); INSERT #c VALUES (0);")));
        Assert.Null(LandBase.Platform.Data.SqlErrorTranslator.Translate(new InvalidOperationException("bug")));
    }

    private sealed record SalesArranged(TenantScenario T, long TenantId, ApiUser Sales1, ApiUser Sales2, ApiUser Cashier1, ApiUser Cashier2,
        long Project, long Tower, List<long> Units, long Cust1, long Cust2);

    private sealed record Seeded(long ScheduleId, long InstallmentId, long Receipt1, long Receipt2);

    /// <summary>
    /// A current schedule with one open installment and two confirmed receipts on the deal, written by the administrator (the schedule and
    /// receipt flows themselves are covered by ContractTests / SalesTests; here only the concurrent allocation matters).
    /// </summary>
    private Task<Seeded> SeedScheduleAndReceiptsAsync(SalesArranged s, long txId, decimal installmentAmount, decimal receiptAmount) =>
        db.AsTenantAdminAsync(s.TenantId, [s.T.LegalEntityId], async c =>
        {
            var sfx = Convert.ToHexString(RandomNumberGenerator.GetBytes(4));
            var tx = await c.QuerySingleAsync<(long LegalEntityId, long ProjectId, long SubdivisionId, long SalesUserId)>(
                "SELECT LegalEntityId, ProjectId, SubdivisionId, SalesUserId FROM sal.[Transaction] WHERE Id = @txId", new { txId });
            var schedule = await c.ExecuteScalarAsync<long>("""
                INSERT col.PaymentSchedule (TenantId, LegalEntityId, ScheduleNo, TransactionId, ProjectId, SubdivisionId, SalesUserId, ScheduleKind, TotalAmount)
                OUTPUT inserted.Id VALUES (@t, @le, 'LTT' + @sfx, @txId, @p, @sub, @seller, 'DEPOSIT', @amount);
                """, new { t = s.TenantId, le = tx.LegalEntityId, sfx, txId, p = tx.ProjectId, sub = tx.SubdivisionId, seller = tx.SalesUserId, amount = installmentAmount });
            var inst = await c.ExecuteScalarAsync<long>("""
                INSERT col.Installment (TenantId, LegalEntityId, ScheduleId, TransactionId, ProjectId, SeqNo, InstallmentName, Component, TriggerType, AmountDue, DueDate)
                VALUES (@t, @le, @schedule, @txId, @p, 1, N'Đợt 1', 'PRINCIPAL', 'MANUAL', @amount, DATEADD(DAY, 10, CAST(SYSUTCDATETIME() AS date)));
                SELECT CAST(SCOPE_IDENTITY() AS bigint);
                """, new { t = s.TenantId, le = tx.LegalEntityId, schedule, txId, p = tx.ProjectId, amount = installmentAmount });
            async Task<long> Receipt(string n) => await c.ExecuteScalarAsync<long>("""
                INSERT pay.ReceiptVoucher (TenantId, LegalEntityId, ReceiptNo, TransactionId, ProjectId, ReceiptChannel, ReceivedDate, Amount, Status,
                    CreatedBy, ConfirmedBy, ConfirmedAt)
                VALUES (@t, @le, 'PT' + @sfx + @n, @txId, @p, 'CASH', CAST(SYSUTCDATETIME() AS date), @amount, 'CONFIRMED', @creator, @confirmer, SYSUTCDATETIME());
                SELECT CAST(SCOPE_IDENTITY() AS bigint);
                """, new { t = s.TenantId, le = tx.LegalEntityId, sfx, n, txId, p = tx.ProjectId, amount = receiptAmount, creator = s.T.MakerId, confirmer = s.T.ApproverId });
            return new Seeded(schedule, inst, await Receipt("A"), await Receipt("B"));
        });

    /// <summary>Released, priced units under an approved price list, a hold policy, two sales people, two cashiers and two customers.</summary>
    private async Task<SalesArranged> SalesArrangeAsync(int unitCount)
    {
        var t = await TenantScenario.CreateAsync(db, Api);
        var tenantId = await TenantIdAsync(t.Code);
        async Task<long> Role(string code, params string[] permissions) =>
            (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;
        async Task<ApiUser> User(string name, long roleId)
        {
            var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
            await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
                new { roleId, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
            await t.ApproveAllPendingAsync(t.Admin2);
            var u = await t.SignInAsync(Api, name);
            u.LegalEntityHeader = t.LegalEntityId.ToString();
            return u;
        }
        var pmRole = await Role("PM_SALES", "prj.project.view", "prj.project.create", "prj.structure.manage", "prop.property.view", "prop.property.manage",
            "prop.propertytype.manage", "prop.pricelist.view", "prop.pricelist.unreleased.view", "prop.pricelist.manage", "prop.property.release");
        var directorRole = await Role("SALES_DIRECTOR", "prj.project.view", "prop.pricelist.view", "prop.pricelist.unreleased.view", "prop.pricelist.approve");
        var salesRole = await Role("SALES", "prj.project.view", "prop.property.view", "crm.customer.view", "crm.customer.create", "crm.consent.view",
            "crm.consent.manage", "sal.transaction.view", "sal.transaction.hold");
        var cashierRole = await Role("CASHIER", "prj.project.view", "sal.transaction.view", "col.schedule.view", "pay.receipt.view", "col.receipt.allocate");
        foreach (var (code, variant, wfType, role) in new[]
                 {
                     ("RULE_SAL", (string?)"SALES", "BUSINESS_RULE", t.ApproverRoleId), ("RULE_CRM", "CRM", "BUSINESS_RULE", t.ApproverRoleId),
                     ("RULE_COL", "COLLECTION", "BUSINESS_RULE", t.ApproverRoleId), ("RULE_TAX", "TAX", "BUSINESS_RULE", t.ApproverRoleId),
                     ("RULE_PROP", "PROPERTY", "BUSINESS_RULE", t.ApproverRoleId), ("RULE_HDO", "HANDOVER", "BUSINESS_RULE", t.ApproverRoleId),
                     ("PRICE", null, "PRICE_LIST", directorRole),
                 })
            await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = code, workflowName = code, documentType = wfType, variant,
                priority = 0, steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = role } } }),
                Created);
        var pm = await User("pm", pmRole);
        var director = await User("director", directorRole);
        await director.StepUp(TenantScenario.NewPassword);
        var sales1 = await User("sales1", salesRole);
        var sales2 = await User("sales2", salesRole);
        var cashier1 = await User("cashier1", cashierRole);
        var cashier2 = await User("cashier2", cashierRole);
        var maker = await t.SignInAsync(Api, "maker");
        var approver = await t.SignInAsync(Api, "approver");
        await approver.StepUp(TenantScenario.NewPassword);
        async Task Rule(string ruleCode, object value)
        {
            var v = await TenantScenario.Ok(maker.Post("/api/v1/core/rules/versions", new { ruleCode, scopeLegalEntityId = t.LegalEntityId, value,
                legalReference = "Quyết định nội bộ (kiểm thử A09)", effectiveFrom = Today }), Created);
            await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{v.Id}/submit"), Ok);
            await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{v.Id}/approve"), Ok);
        }

        var project = (await TenantScenario.Ok(pm.Post("/api/v1/prj/projects", new { projectCode = "A09", projectName = "Dự án kiểm thử đồng thời",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        var tower = (await TenantScenario.Ok(pm.Post($"/api/v1/prj/projects/{project}/subdivisions", new { subdivisionCode = "T1",
            subdivisionName = "Tháp 1", subdivisionType = "TOWER" }), Created)).Id;
        var type = (await TenantScenario.Ok(pm.Post("/api/v1/prop/property-types", new { typeCode = "APT", typeName = "Căn hộ", category = "APARTMENT",
            defaultAreaBasis = "NET" }), Created)).Id;
        var units = new List<long>();
        foreach (var no in Enumerable.Range(1, unitCount).Select(i => i.ToString("00")))
            units.Add((await TenantScenario.Ok(pm.Post("/api/v1/prop/properties", new { projectId = project, subdivisionId = tower, propertyTypeId = type,
                propertyCode = $"B-08{no}", floorNo = "8", unitNo = no, netAreaM2 = 70m }), Created)).Id);

        await Rule("TAX_VAT", new { ratePct = 10, landDeductionMethod = "PER_LINE_INPUT", invoiceTiming = "ON_COLLECTION" });
        await Rule("MAINTENANCE_FUND", new { pctOfPriceExVat = 2, collectedAtInstallment = "HANDOVER" });
        await Rule("PRICE_ROUNDING", new { currency = "VND", decimals = 0, mode = "AWAY_FROM_ZERO", level = "LINE" });
        var pl = (await TenantScenario.Ok(pm.Post("/api/v1/prop/price-lists", new { projectId = project, priceListCode = "BG1", priceListName = "Bảng giá" }), Created)).Id;
        var vid = (await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-lists/{pl}/versions", new { effectiveFrom = TenantScenario.RecentInstantToday() }), Created)).Id;
        var priced = await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-list-versions/{vid}/lines", new
        {
            lines = units.Select(p => new { propertyId = p, unitPriceExVat = 50_000_000m, landValueDeductible = 500_000_000m }).ToArray(),
        }), Ok);
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-list-versions/{vid}/submit", new { rowVersion = priced.Data.GetProperty("rowVersion").GetString() }), Ok);
        var inbox = await TenantScenario.Ok(director.Get("/api/v1/wf/tasks?box=inbox"), Ok);
        var task = inbox.Data.GetProperty("items").EnumerateArray()
            .Single(x => x.GetProperty("documentType").GetString() == "PRICE_LIST" && x.GetProperty("documentId").GetInt64() == vid);
        await TenantScenario.Ok(director.Post($"/api/v1/wf/tasks/{task.GetProperty("taskId").GetInt64()}/act", new { action = "APPROVE" }), Ok);
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteAsync("UPDATE prj.Subdivision SET SalesGateLevel = 'HOLD' WHERE Id = @tower", new { tower }));
        await TenantScenario.Ok(pm.Post("/api/v1/prop/properties/release", new { propertyIds = units, reason = "Mở bán kiểm thử" }), Ok);

        await Rule("CRM_CONSENT_PURPOSES", new { policyVersion = "2026.1", purposes = new object[]
        {
            new { code = "CONTRACT", name = "Giao kết và thực hiện hợp đồng", requiredFor = new[] { "CUSTOMER_CREATE", "LEAD_CONVERT", "TRANSACTION_CREATE" } },
        } });
        await Rule("SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 5, allowMoney = false, queueEnabled = false, extensionHours = 12, maxExtensions = 1 });
        object Customer(string name, string idNo, string phone) => new
        {
            customerType = "INDIVIDUAL", fullName = name, dateOfBirth = "1985-03-04", nationalityCode = "VN",
            identities = new[] { new { idType = "CCCD", idNumber = idNo, issuedDate = "2021-05-01", issuedPlace = "Cục CS QLHC về TTXH", isPrimary = true } },
            contactPoints = new[] { new { channel = "PHONE", value = phone, isPrimary = true } },
            consents = new[] { new { purposeCode = "CONTRACT", policyVersion = "2026.1", granted = true, channel = "PAPER" } },
        };
        var c1 = (await TenantScenario.Ok(sales1.Post("/api/v1/crm/customers", Customer("Lê Văn Cường", "079085000333", "0912000333")), Created)).Id;
        var c2 = (await TenantScenario.Ok(sales2.Post("/api/v1/crm/customers", Customer("Phạm Thị Dung", "079085000444", "0912000444")), Created)).Id;
        return new SalesArranged(t, tenantId, sales1, sales2, cashier1, cashier2, project, tower, units, c1, c2);
    }

    private async Task<long> TenantIdAsync(string code)
    {
        await using var s = new SqlConnection(db.SystemConnectionString);
        await s.OpenAsync();
        await s.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        return await s.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @code", new { code });
    }
}
