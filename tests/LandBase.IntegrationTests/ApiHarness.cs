using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using LandBase.Platform.Data;
using LandBase.Platform.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace LandBase.IntegrationTests;

/// <summary>The real API (same pipeline as production) on the test database, with the runtime login and a random signing key.</summary>
public sealed class ApiFactory(SqlFixture db) : WebApplicationFactory<Program>
{
    public string SigningKey { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Database:ConnectionString", db.RuntimeConnectionString);
        builder.UseSetting("Auth:SigningKey", SigningKey);
        builder.UseSetting("RateLimit:AuthPerMinute", "100000");
    }
}

/// <summary>A user agent: keeps its access token and refresh cookie like the SPA would.</summary>
public sealed class ApiUser(HttpClient http)
{
    public string? AccessToken { get; set; }
    public string? RefreshCookie { get; set; }
    public string? LegalEntityHeader { get; set; }

    public sealed record Result(HttpStatusCode Status, JsonElement Body)
    {
        public JsonElement Data => Body.GetProperty("data");
        public string? ErrorCode => Body.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object ? e.GetProperty("code").GetString() : null;
        public long Id => Data.GetProperty("id").GetInt64();
        public override string ToString() => $"{(int)Status} {Body}";
    }

    public Task<Result> Get(string url) => Send(HttpMethod.Get, url, null);
    public Task<Result> Post(string url, object? body = null) => Send(HttpMethod.Post, url, body);
    public Task<Result> Delete(string url) => Send(HttpMethod.Delete, url, null);

    public async Task<Result> Send(HttpMethod method, string url, object? body, string? rawJson = null)
    {
        using var req = new HttpRequestMessage(method, url);
        if (AccessToken is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AccessToken);
        if (RefreshCookie is not null) req.Headers.Add("Cookie", $"{AuthCookie}={RefreshCookie}");
        if (LegalEntityHeader is not null) req.Headers.Add("X-Legal-Entity-Id", LegalEntityHeader);
        if (rawJson is not null) req.Content = new StringContent(rawJson, System.Text.Encoding.UTF8, "application/json");
        else if (body is not null) req.Content = JsonContent.Create(body);
        using var res = await http.SendAsync(req);
        if (res.Headers.TryGetValues("Set-Cookie", out var cookies))
            foreach (var c in cookies.Where(c => c.StartsWith(AuthCookie + "=", StringComparison.Ordinal)))
            {
                Assert.Contains("httponly", c, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("secure", c, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("samesite=strict", c, StringComparison.OrdinalIgnoreCase);
                var value = c[(AuthCookie.Length + 1)..c.IndexOf(';')];
                RefreshCookie = value.Length == 0 ? null : value;
            }
        var text = await res.Content.ReadAsStringAsync();
        var json = string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement.Clone();
        return new Result(res.StatusCode, json);
    }

    public async Task<Result> Login(string tenant, string user, string password)
    {
        var r = await Post("/api/v1/auth/login", new { tenantCode = tenant, userName = user, password });
        if (r.Status == HttpStatusCode.OK) AccessToken = r.Data.GetProperty("accessToken").GetString();
        return r;
    }

    public async Task<Result> ChangePassword(string current, string next)
    {
        var r = await Post("/api/v1/auth/change-password", new { currentPassword = current, newPassword = next });
        Assert.True(r.Status == HttpStatusCode.OK, r.ToString());
        AccessToken = r.Data.GetProperty("accessToken").GetString();
        return r;
    }

    public async Task StepUp(string password)
    {
        var r = await Post("/api/v1/security/step-up", new { password });
        Assert.True(r.Status == HttpStatusCode.OK, r.ToString());
    }

    private const string AuthCookie = "lb_rt";
}

/// <summary>Creates a tenant the way a customer would: bootstrap admin, then legal entity, users, roles and assignments through the API.</summary>
public sealed class TenantScenario
{
    public const string Password = "Initial-pass-2027";
    public const string NewPassword = "Changed-pass-2027";
    public required string Code { get; init; }
    public required long LegalEntityId { get; init; }
    public required long MakerId { get; init; }
    public required long ApproverId { get; init; }
    public required long MakerRoleId { get; init; }
    public required ApiUser Admin { get; init; }

    public static async Task<TenantScenario> CreateAsync(SqlFixture db, ApiFactory api)
    {
        var code = "T" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4));
        var boot = new TenantBootstrapper(new DbSessionFactory(db.Options()), new PasswordService(new AuthOptions()));
        Assert.True(await boot.RunAsync(new(code, "Tenant " + code, "admin", "admin@" + code + ".test", "Quản trị", Password), db.AdminDbConnectionString));
        Assert.False(await boot.RunAsync(new(code, "again", "admin", "x@x.test", "x", Password), db.AdminDbConnectionString)); // idempotent

        var admin = new ApiUser(api.CreateClient());
        Assert.Equal(HttpStatusCode.OK, (await admin.Login(code, "admin", Password)).Status);
        await admin.ChangePassword(Password, NewPassword);
        await admin.StepUp(NewPassword);

        var le = (await admin.Post("/api/v1/core/legal-entities", new { code = "LE1", legalName = "Công ty dự án 1", entityType = "PROJECT_COMPANY" })).Id;
        var maker = await CreateUser(admin, "maker", le);
        var approver = await CreateUser(admin, "approver", le);
        var makerRole = (await admin.Post("/api/v1/core/roles", new { code = "RULE_MAKER", name = "Lập quy tắc",
            permissions = new[] { "core.rule.view", "core.rule.manage" } })).Id;
        var approverRole = (await admin.Post("/api/v1/core/roles", new { code = "RULE_APPROVER", name = "Duyệt quy tắc",
            permissions = new[] { "core.rule.view", "core.rule.approve" } })).Id;
        var scope = new { v = 1, legalEntityIds = new[] { le } };
        Assert.Equal(HttpStatusCode.Created, (await admin.Post($"/api/v1/core/users/{maker}/role-assignments", new { roleId = makerRole, scope })).Status);
        Assert.Equal(HttpStatusCode.Created, (await admin.Post($"/api/v1/core/users/{approver}/role-assignments", new { roleId = approverRole, scope })).Status);
        return new TenantScenario { Code = code, LegalEntityId = le, MakerId = maker, ApproverId = approver, MakerRoleId = makerRole, Admin = admin };
    }

    private static async Task<long> CreateUser(ApiUser admin, string name, long le)
    {
        var r = await admin.Post("/api/v1/core/users", new { userName = name, email = name + "@example.test", fullName = name, initialPassword = Password,
            legalEntityIds = new[] { le }, defaultLegalEntityId = le });
        Assert.True(r.Status == HttpStatusCode.Created, r.ToString());
        return r.Id;
    }

    /// <summary>Logs a created user in and performs the mandatory first password change.</summary>
    public async Task<ApiUser> SignInAsync(ApiFactory api, string userName)
    {
        var u = new ApiUser(api.CreateClient());
        var r = await u.Login(Code, userName, Password);
        Assert.True(r.Data.GetProperty("mustChangePassword").GetBoolean());
        await u.ChangePassword(Password, NewPassword);
        return u;
    }
}
