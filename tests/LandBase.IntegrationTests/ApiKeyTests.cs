using System.Net;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-069: partner systems call the internal API with an API key (X-Api-Key). Each key has its own SYSTEM service account whose roles decide what
/// it may do; human-only and step-up permissions stay closed, so a key never approves anything. The secret is shown once and stored only as a hash.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class ApiKeyTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;

    private static object ProjectBody(string code) => new
    {
        projectCode = code, projectName = "Dự án " + code, projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79", address = "TP.HCM",
        landAreaM2 = 12000m, plannedUnits = 500,
    };

    private async Task<SqlConnection> SystemAsync()
    {
        var c = new SqlConnection(db.SystemConnectionString);
        await c.OpenAsync();
        await c.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        return c;
    }

    private static ApiUser KeyUser(HttpClient client, string key)
    {
        var u = new ApiUser(client);
        u.Headers["X-Api-Key"] = key;
        return u;
    }

    [SkippableFact]
    public async Task Api_key_acts_as_its_service_account_within_its_roles_and_legal_entities_and_never_approves()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var admin = t.Admin;
        var le2 = (await TenantScenario.Ok(admin.Post("/api/v1/core/legal-entities", new { code = "LE2", legalName = "Công ty dự án 2",
            entityType = "PROJECT_COMPANY" }), Created)).Id;

        // A project in each legal entity, created by a person.
        var prjRole = (await TenantScenario.Ok(admin.Post("/api/v1/core/roles", new { code = "PRJ_RW", name = "Dự án",
            permissions = new[] { "prj.project.view", "prj.project.create" } }), Created)).Id;
        var pm = (await TenantScenario.Ok(admin.Post("/api/v1/core/users", new { userName = "pm", email = "pm@example.test", fullName = "pm",
            initialPassword = TenantScenario.Password, legalEntityIds = new[] { t.LegalEntityId, le2 }, defaultLegalEntityId = t.LegalEntityId }), Created)).Id;
        await TenantScenario.Ok(admin.Post($"/api/v1/core/users/{pm}/role-assignments",
            new { roleId = prjRole, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId, le2 } } }), Created);
        var pmUser = await t.SignInAsync(Api, "pm");
        pmUser.LegalEntityHeader = t.LegalEntityId.ToString();
        var p1 = (await TenantScenario.Ok(pmUser.Post("/api/v1/prj/projects", ProjectBody("KEYP1")), Created)).Id;
        pmUser.LegalEntityHeader = le2.ToString();
        var p2 = (await TenantScenario.Ok(pmUser.Post("/api/v1/prj/projects", ProjectBody("KEYP2")), Created)).Id;

        // Create the key (legal entity 1 only); the answer is the only place the secret appears and is not stored for idempotent replay.
        admin.IdempotencyKey = "apikey-create-" + Guid.NewGuid().ToString("N");
        var created = await TenantScenario.Ok(admin.Post("/api/v1/core/api-clients",
            new { clientName = "Hệ thống CRM đối tác", legalEntityIds = new[] { t.LegalEntityId } }), Created);
        admin.IdempotencyKey = null;
        var key = created.Data.GetProperty("key").GetString()!;
        var prefix = created.Data.GetProperty("keyPrefix").GetString()!;
        var clientId = created.Id;
        var serviceUserId = created.Data.GetProperty("serviceUserId").GetInt64();
        Assert.StartsWith($"lck_{prefix}_", key);
        var secret = key[(5 + prefix.Length)..];

        // The service account is not a person: not in the users list, cannot sign in.
        var users = await TenantScenario.Ok(admin.Get("/api/v1/core/users"), Ok);
        Assert.DoesNotContain(users.Data.EnumerateArray(), u => u.GetProperty("id").GetInt64() == serviceUserId);
        var userName = "api-" + prefix;
        Assert.Equal(HttpStatusCode.Unauthorized, (await new ApiUser(Api.CreateClient()).Login(t.Code, userName, "Any-password-2027")).Status);

        var k = KeyUser(Api.CreateClient(), key);
        // No role yet: authenticated but forbidden.
        Assert.Equal("FORBIDDEN", (await k.Get("/api/v1/prj/projects")).ErrorCode);
        await TenantScenario.Ok(admin.Post($"/api/v1/core/users/{serviceUserId}/role-assignments",
            new { roleId = prjRole, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        var list = await TenantScenario.Ok(k.Get("/api/v1/prj/projects"), Ok);
        var visible = list.Data.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).ToList();
        Assert.Contains(p1, visible);
        Assert.DoesNotContain(p2, visible);
        k.LegalEntityHeader = le2.ToString();
        Assert.Equal("LEGAL_ENTITY_FORBIDDEN", (await k.Get("/api/v1/prj/projects")).ErrorCode);
        k.LegalEntityHeader = null;
        // A write through the key is recorded under the service account.
        var p3 = (await TenantScenario.Ok(k.Post("/api/v1/prj/projects", ProjectBody("KEYP3")), Created)).Id;

        // Never the account / security / portal routes; never both credentials at once.
        Assert.Equal("API_KEY_ROUTE_FORBIDDEN", (await k.Get("/api/v1/auth/me")).ErrorCode);
        Assert.Equal("API_KEY_ROUTE_FORBIDDEN", (await k.Post("/api/v1/security/step-up", new { password = "x" })).ErrorCode);
        Assert.Equal("API_KEY_ROUTE_FORBIDDEN", (await k.Get("/api/v1/customer/me/transactions")).ErrorCode);
        var both = KeyUser(Api.CreateClient(), key);
        both.AccessToken = admin.AccessToken;
        var ambiguous = await both.Get("/api/v1/prj/projects");
        Assert.Equal((HttpStatusCode.BadRequest, "AUTH_AMBIGUOUS_CREDENTIALS"), (ambiguous.Status, ambiguous.ErrorCode));

        // A critical role (two-person approval) – while it waits, the key cannot act on the approval task; once granted, step-up permissions
        // stay closed (no step-up for keys) and human-only permissions stay denied.
        var critRole = (await TenantScenario.Ok(admin.Post("/api/v1/core/roles", new { code = "KEY_CRIT", name = "Quyền trọng yếu cho khoá",
            permissions = new[] { "core.role.view", "core.role.manage", "core.apiclient.manage", "wf.instance.view" } }), Created)).Id;
        var pending = await TenantScenario.Ok(admin.Post($"/api/v1/core/users/{serviceUserId}/role-assignments",
            new { roleId = critRole, scope = new { v = 1, all = true } }), Created);
        Assert.Equal("PENDING_APPROVAL", pending.Data.GetProperty("status").GetString());
        var inbox = await TenantScenario.Ok(t.Admin2.Get("/api/v1/wf/tasks?box=inbox"), Ok);
        var taskId = inbox.Data.GetProperty("items").EnumerateArray().Single().GetProperty("taskId").GetInt64();
        var act = await k.Post($"/api/v1/wf/tasks/{taskId}/act", new { action = "APPROVE" });
        Assert.True(act.Status is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, act.ToString());
        await t.ApproveAllPendingAsync(t.Admin2);
        await TenantScenario.Ok(k.Get("/api/v1/core/roles"), Ok);
        Assert.Equal("STEP_UP_REQUIRED", (await k.Post("/api/v1/core/roles", new { code = "BY_KEY", name = "x", permissions = new[] { "core.role.view" } })).ErrorCode);
        Assert.Equal("FORBIDDEN", (await k.Get("/api/v1/core/api-clients")).ErrorCode);
        Assert.Empty((await TenantScenario.Ok(k.Get("/api/v1/wf/tasks?box=inbox"), Ok)).Data.GetProperty("items").EnumerateArray());

        // Management: only administrators; the list shows the prefix, never the secret; LastUsedAt is filled.
        var maker = await t.SignInAsync(Api, "maker");
        Assert.Equal("FORBIDDEN", (await maker.Get("/api/v1/core/api-clients")).ErrorCode);
        Assert.Equal("FORBIDDEN", (await maker.Post("/api/v1/core/api-clients", new { clientName = "x", legalEntityIds = new[] { t.LegalEntityId } })).ErrorCode);
        var clients = await TenantScenario.Ok(admin.Get("/api/v1/core/api-clients"), Ok);
        Assert.DoesNotContain(secret, clients.Body.GetRawText());
        var row = clients.Data.EnumerateArray().Single(c => c.GetProperty("id").GetInt64() == clientId);
        Assert.Equal(prefix, row.GetProperty("keyPrefix").GetString());
        Assert.Equal("ACTIVE", row.GetProperty("status").GetString());
        Assert.NotEqual(System.Text.Json.JsonValueKind.Null, row.GetProperty("lastUsedAt").ValueKind);
        Assert.Equal([t.LegalEntityId], row.GetProperty("legalEntityIds").EnumerateArray().Select(x => x.GetInt64()));
        Assert.Equal("VALIDATION_ERROR", (await admin.Post("/api/v1/core/api-clients", new { clientName = "x", legalEntityIds = Array.Empty<long>() })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await admin.Post("/api/v1/core/api-clients",
            new { clientName = "x", legalEntityIds = new[] { t.LegalEntityId }, expiresAt = DateTime.UtcNow.AddDays(-1) })).ErrorCode);

        await using (var sys = await SystemAsync())
        {
            var tenantId = await sys.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @Code", new { t.Code });
            var audit = string.Join("\n", await sys.QueryAsync<string>(
                "SELECT CONCAT(EntityName, ' ', ISNULL(BeforeJson, ''), ' ', ISNULL(AfterJson, '')) FROM core.AuditLog WHERE TenantId = @tenantId", new { tenantId }));
            Assert.Contains("core.ApiClient", audit);
            Assert.DoesNotContain(secret, audit);
            var stored = string.Join("\n", await sys.QueryAsync<string>(
                "SELECT ISNULL(ResponseJson, '') FROM core.IdempotencyRecord WHERE TenantId = @tenantId", new { tenantId }));
            Assert.DoesNotContain(secret, stored);
            Assert.Equal(serviceUserId, await sys.ExecuteScalarAsync<long>("SELECT CreatedBy FROM prj.Project WHERE Id = @p3", new { p3 }));
            var hash = await sys.ExecuteScalarAsync<byte[]>("SELECT KeyHash FROM core.ApiClient WHERE Id = @clientId", new { clientId });
            Assert.Equal(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(secret)), hash);
        }

        // Garbage, unknown prefix, right prefix with the wrong secret: 401 with the standard envelope.
        foreach (var bad in new[] { "garbage", "lck_000000000000_abc", $"lck_{prefix}_{new string('A', 43)}", key + "x" })
        {
            var r = await KeyUser(Api.CreateClient(), bad).Get("/api/v1/prj/projects");
            Assert.Equal((HttpStatusCode.Unauthorized, "UNAUTHORIZED"), (r.Status, r.ErrorCode));
        }

        // Expired: 401.
        await using (var sys = await SystemAsync())
            await sys.ExecuteAsync("UPDATE core.ApiClient SET ExpiresAt = DATEADD(minute, -1, SYSUTCDATETIME()) WHERE Id = @clientId", new { clientId });
        Assert.Equal(HttpStatusCode.Unauthorized, (await k.Get("/api/v1/prj/projects")).Status);
        await using (var sys = await SystemAsync())
            await sys.ExecuteAsync("UPDATE core.ApiClient SET ExpiresAt = NULL WHERE Id = @clientId", new { clientId });
        await TenantScenario.Ok(k.Get("/api/v1/prj/projects"), Ok);

        // Rotation: a new key, then revoke the old one – the old one is 401 at once.
        var second = await TenantScenario.Ok(admin.Post("/api/v1/core/api-clients",
            new { clientName = "CRM đối tác (khoá mới)", legalEntityIds = new[] { t.LegalEntityId }, expiresAt = DateTime.UtcNow.AddDays(90) }), Created);
        Assert.NotEqual(serviceUserId, second.Data.GetProperty("serviceUserId").GetInt64());
        await TenantScenario.Ok(admin.Post($"/api/v1/core/api-clients/{clientId}/revoke"), Ok);
        Assert.Equal("API_CLIENT_ALREADY_REVOKED", (await admin.Post($"/api/v1/core/api-clients/{clientId}/revoke")).ErrorCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await k.Get("/api/v1/prj/projects")).Status);
        var k2 = KeyUser(Api.CreateClient(), second.Data.GetProperty("key").GetString()!);
        Assert.Equal("FORBIDDEN", (await k2.Get("/api/v1/prj/projects")).ErrorCode); // roles belong to the service account, not carried over
    }

    [SkippableFact]
    public async Task Api_key_posts_need_an_idempotency_key_and_each_key_is_rate_limited()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var role = (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code = "PRJ_KEY", name = "Dự án",
            permissions = new[] { "prj.project.view", "prj.project.create" } }), Created)).Id;
        var created = await TenantScenario.Ok(t.Admin.Post("/api/v1/core/api-clients",
            new { clientName = "Đối tác", legalEntityIds = new[] { t.LegalEntityId } }), Created);
        var key = created.Data.GetProperty("key").GetString()!;
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{created.Data.GetProperty("serviceUserId").GetInt64()}/role-assignments",
            new { roleId = role, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);

        using (var strictApi = Api.WithWebHostBuilder(b => b.UseSetting("Idempotency:Enforce", "true")))
        {
            var k = KeyUser(strictApi.CreateClient(), key);
            Assert.Equal("IDEMPOTENCY_KEY_REQUIRED", (await k.Post("/api/v1/prj/projects", ProjectBody("IDEM1"))).ErrorCode);
            k.IdempotencyKey = "key-post-" + Guid.NewGuid().ToString("N");
            var first = await TenantScenario.Ok(k.Post("/api/v1/prj/projects", ProjectBody("IDEM1")), Created);
            var replay = await TenantScenario.Ok(k.Post("/api/v1/prj/projects", ProjectBody("IDEM1")), Created);
            Assert.Equal(first.Id, replay.Id);
        }

        using var limitedApi = Api.WithWebHostBuilder(b => b.UseSetting("ApiKeys:PermitPerMinute", "3"));
        var limited = KeyUser(limitedApi.CreateClient(), key);
        for (var i = 0; i < 3; i++) await TenantScenario.Ok(limited.Get("/api/v1/prj/projects"), Ok);
        var throttled = await limited.Get("/api/v1/prj/projects");
        Assert.Equal(((HttpStatusCode)429, "RATE_LIMITED"), (throttled.Status, throttled.ErrorCode));
        // Requests without a key are not affected by the per-key limit.
        var person = new ApiUser(limitedApi.CreateClient()) { AccessToken = t.Admin.AccessToken };
        for (var i = 0; i < 5; i++) await TenantScenario.Ok(person.Get("/api/v1/core/api-clients"), Ok);
    }
}
