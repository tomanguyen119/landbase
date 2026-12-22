using System.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using LandBase.Platform.AI.Abstractions;
using LandBase.Platform.Data;
using LandBase.Platform.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.IntegrationTests;

/// <summary>The real API (same pipeline as production) on the test database, with the runtime login and a random signing key.</summary>
public sealed class ApiFactory(SqlFixture db) : WebApplicationFactory<Program>
{
    public string SigningKey { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Database:ConnectionString", db.RuntimeConnectionString);
        if (Sql2014Guard.Legacy) builder.UseSetting("Database:SqlCompatibility", "legacy");   // ADR-106
        builder.UseSetting("Auth:SigningKey", SigningKey);
        builder.UseSetting("RateLimit:AuthPerMinute", "100000");
        builder.UseSetting("RateLimit:QrStartPerTenMinutes", "100000");   // ADR-128; QrLoginTests checks the limit with its own host
        builder.UseSetting("RateLimit:AuthPollPerMinute", "100000");
        builder.UseSetting("ApiKeys:PermitPerMinute", "100000");
        builder.UseSetting("Documents:UrlSigningKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        builder.UseSetting("Documents:LocalRoot", StorageRoot);
        builder.UseSetting("Documents:MaxFileBytes", MaxFileBytes.ToString());
        // AI: a scripted stand-in for the provider (registered last, so it wins over the Anthropic adapter); never a real key or call.
        builder.UseSetting("Pii:Keys:t1", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        builder.UseSetting("Pii:ActiveKeyId", "t1");
        builder.UseSetting("Pii:HashKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        builder.UseSetting("AiSecrets:test_key", "not-a-real-key");
        builder.UseSetting("Auth:PublicWebUrl", "https://erp.example.test");
        builder.UseSetting("Documents:ClamAvHost", "127.0.0.1");
        builder.UseSetting("Documents:ClamAvPort", Clamd.Port.ToString());
        builder.UseSetting("Documents:ScanTimeoutSeconds", "5");
        // Most scenarios post without a key; enforcement (ADR-060) is switched on and checked in ContractTests.
        builder.UseSetting("Idempotency:Enforce", "false");
        builder.UseSetting("Automation:Enabled", "false");
        builder.UseSetting("ReportSchedules:Enabled", "false");   // ADR-078: tests trigger ReportScheduleJob explicitly
        // Notification stream (ADR-071): fast polling / session re-check so the streaming tests finish in seconds.
        builder.UseSetting("Realtime:PollSeconds", "1");
        builder.UseSetting("Realtime:SessionCheckSeconds", "1");
        builder.UseSetting("Realtime:HeartbeatSeconds", "2");
        // SMS / Zalo OA (ADR-064): dummy keys; every provider call goes to FakeProviders below, never to the Internet.
        builder.UseSetting("Messaging:Sms:Provider", "ESMS");
        builder.UseSetting("Messaging:Sms:ApiKey", "test-esms-key");
        builder.UseSetting("Messaging:Sms:SecretKey", "test-esms-secret");
        builder.UseSetting("Messaging:Sms:BrandName", "LANDBASE");
        builder.UseSetting("Messaging:Zalo:AppId", "1234567890");
        builder.UseSetting("Messaging:Zalo:SecretKey", "test-zalo-secret");
        builder.UseSetting("Messaging:Zalo:RefreshToken", "rt-initial");
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<ILlmProvider>(Llm);
            s.AddSingleton<LandBase.Platform.AI.IAiTurnObserver>(Turns); // ADR-100: the eval suite reads turn traces through the platform seam
            s.AddSingleton<LandBase.Platform.Abstractions.IEmailQueue>(Mail); // captured, never sent
            s.AddSingleton(new LandBase.Platform.Notifications.MessagingHttp(new HttpClient(Providers)));
            // Agency commission (ADR-076): a tenant may script its deals; every other tenant reads the real M09/M12/M06 data.
            s.AddScoped<LandBase.Modules.Agency.Commission.IAgencyDealSource>(sp => new ScriptedAgencyDeals(
                sp.GetRequiredService<LandBase.Modules.Agency.Commission.AgencyDealSource>(), sp.GetRequiredService<LandBase.Platform.Abstractions.IDataContextAccessor>(), AgencyDeals));
        });
    }

    public FakeLlm Llm { get; } = new();
    public AiEval.CapturedTurns Turns { get; } = new();
    /// <summary>Scripted agency deals per tenant id (commission tests); a tenant without a script uses the real deal source.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<long, List<LandBase.Modules.Agency.Commission.AgencyDeal>> AgencyDeals { get; } = new();
    public CapturedMail Mail { get; } = new();
    public FakeProviders Providers { get; } = new();
    public FakeClamd Clamd { get; } = new();

    /// <summary>Small limit so the size check is testable without 50 MB uploads.</summary>
    public const long MaxFileBytes = 1024 * 1024;
    public string StorageRoot { get; } = Path.Combine(Path.GetTempPath(), "lb-docs-" + Guid.NewGuid().ToString("N"));

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) Clamd.Dispose();
        if (disposing && Directory.Exists(StorageRoot)) Directory.Delete(StorageRoot, recursive: true);
    }
}

/// <summary>A user agent: keeps its access token and refresh cookie like the SPA would.</summary>
public sealed class ApiUser(HttpClient http)
{
    public string? AccessToken { get; set; }
    public string? RefreshCookie { get; set; }
    public string? LegalEntityHeader { get; set; }
    /// <summary>Sent as Idempotency-Key on every request while set.</summary>
    public string? IdempotencyKey { get; set; }
    /// <summary>Extra request headers (e.g. X-Api-Key for a partner system, ADR-069).</summary>
    public Dictionary<string, string> Headers { get; } = new();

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
    public Task<Result> Put(string url, object? body = null) => Send(HttpMethod.Put, url, body);

    /// <summary>multipart/form-data upload: one file in field "file" plus text fields.</summary>
    public Task<Result> Upload(string url, string fileName, byte[] content, IDictionary<string, string>? fields = null)
    {
        var form = new MultipartFormDataContent();
        foreach (var (k, v) in fields ?? new Dictionary<string, string>()) form.Add(new StringContent(v), k);
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        return Send(HttpMethod.Post, url, null, content: form);
    }

    /// <summary>Raw GET (downloads): status, bytes and response headers.</summary>
    public async Task<(HttpStatusCode Status, byte[] Bytes, HttpResponseMessage Response)> GetRaw(string url)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (AccessToken is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AccessToken);
        var res = await http.SendAsync(req);
        return (res.StatusCode, await res.Content.ReadAsByteArrayAsync(), res);
    }

    /// <summary>Raw POST of a JSON body (file responses): status, bytes and response headers.</summary>
    public async Task<(HttpStatusCode Status, byte[] Bytes, HttpResponseMessage Response)> PostRaw(string url, object body)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        if (AccessToken is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AccessToken);
        if (LegalEntityHeader is not null) req.Headers.Add("X-Legal-Entity-Id", LegalEntityHeader);
        foreach (var (k, v) in Headers) req.Headers.Add(k, v);
        var res = await http.SendAsync(req);
        return (res.StatusCode, await res.Content.ReadAsByteArrayAsync(), res);
    }

    public async Task<Result> Send(HttpMethod method, string url, object? body, string? rawJson = null, HttpContent? content = null)
    {
        using var req = new HttpRequestMessage(method, url);
        if (content is not null) req.Content = content;
        if (AccessToken is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AccessToken);
        if (RefreshCookie is not null) req.Headers.Add("Cookie", $"{AuthCookie}={RefreshCookie}");
        if (LegalEntityHeader is not null) req.Headers.Add("X-Legal-Entity-Id", LegalEntityHeader);
        if (IdempotencyKey is not null) req.Headers.Add("Idempotency-Key", IdempotencyKey);
        foreach (var (k, v) in Headers) req.Headers.Add(k, v);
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

/// <summary>
/// Creates a tenant the way a customer would: bootstrap administrator + a second administrator (Migrator --add-admin), then through the API:
/// legal entity, users, roles, workflow definitions (ROLE_ASSIGNMENT approved by the other administrator, BUSINESS_RULE/ACCOUNTING by
/// RULE_APPROVER) and role assignments – the critical one approved by the second administrator.
/// </summary>
public sealed class TenantScenario
{
    /// <summary>One minute ago, but never before the start of today in Vietnam (UTC+7): rules approved "today" must already be in force at
    /// this instant, even when a test runs in the first minute after midnight Vietnam time.</summary>
    public static DateTime RecentInstantToday()
    {
        var now = DateTime.UtcNow;
        var startOfVietnamDay = now.AddHours(7).Date.AddHours(-7);
        var instant = now.AddMinutes(-1);
        return instant < startOfVietnamDay ? startOfVietnamDay : instant;
    }

    public const string Password = "Initial-pass-2027";
    public const string NewPassword = "Changed-pass-2027";
    public required string Code { get; init; }
    public required long LegalEntityId { get; init; }
    public required long MakerId { get; init; }
    public required long ApproverId { get; init; }
    public required long MakerRoleId { get; init; }
    public required long ApproverRoleId { get; init; }
    public required ApiUser Admin { get; init; }
    public required ApiUser Admin2 { get; init; }

    public static async Task<TenantScenario> CreateAsync(SqlFixture db, ApiFactory api)
    {
        var code = "T" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4));
        var boot = new TenantBootstrapper(new DbSessionFactory(db.Options()), new PasswordService(new AuthOptions()));
        Assert.True(await boot.RunAsync(new(code, "Tenant " + code, "admin", "admin@" + code + ".test", "Quản trị", Password), db.AdminDbConnectionString));
        Assert.False(await boot.RunAsync(new(code, "again", "admin", "x@x.test", "x", Password), db.AdminDbConnectionString)); // idempotent
        Assert.True(await boot.AddAdministratorAsync(code, "admin2", "admin2@" + code + ".test", "Quản trị 2", Password, db.AdminDbConnectionString));
        Assert.False(await boot.AddAdministratorAsync(code, "admin2", "y@y.test", "y", Password, db.AdminDbConnectionString));

        var admin = await AdminAsync(api, code, "admin");
        var admin2 = await AdminAsync(api, code, "admin2");

        var le = (await admin.Post("/api/v1/core/legal-entities", new { code = "LE1", legalName = "Công ty dự án 1", entityType = "PROJECT_COMPANY" })).Id;
        var maker = await CreateUser(admin, "maker", le);
        var approver = await CreateUser(admin, "approver", le);
        var makerRole = (await admin.Post("/api/v1/core/roles", new { code = "RULE_MAKER", name = "Lập quy tắc",
            permissions = new[] { "core.rule.view", "core.rule.manage" } })).Id;
        var approverRole = (await admin.Post("/api/v1/core/roles", new { code = "RULE_APPROVER", name = "Duyệt quy tắc",
            permissions = new[] { "core.rule.view", "core.rule.approve" } })).Id;

        await Ok(admin.Post("/api/v1/wf/definitions", new { workflowCode = "ROLE_GRANT", workflowName = "Duyệt gán vai trò", documentType = "ROLE_ASSIGNMENT",
            priority = 0, steps = new[] { new { stepNo = 1, stepName = "Quản trị thứ hai", approvalMode = "ANY", approverType = "TENANT_ADMIN" } } }),
            HttpStatusCode.Created);
        await Ok(admin.Post("/api/v1/wf/definitions", new { workflowCode = "RULE_ACC", workflowName = "Duyệt quy tắc kế toán", documentType = "BUSINESS_RULE",
            variant = "ACCOUNTING", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Kế toán trưởng", approvalMode = "ANY", approverType = "ROLE", approverRoleId = approverRole } } }),
            HttpStatusCode.Created);

        var scope = new { v = 1, legalEntityIds = new[] { le } };
        var m = await admin.Post($"/api/v1/core/users/{maker}/role-assignments", new { roleId = makerRole, scope });
        Assert.Equal((HttpStatusCode.Created, "ACTIVE"), (m.Status, m.Data.GetProperty("status").GetString())); // no critical permission
        var a = await admin.Post($"/api/v1/core/users/{approver}/role-assignments", new { roleId = approverRole, scope });
        Assert.True(a.Status == HttpStatusCode.Created, a.ToString());
        Assert.Equal("PENDING_APPROVAL", a.Data.GetProperty("status").GetString());
        var t = new TenantScenario { Code = code, LegalEntityId = le, MakerId = maker, ApproverId = approver, MakerRoleId = makerRole,
            ApproverRoleId = approverRole, Admin = admin, Admin2 = admin2 };
        await t.ApproveAllPendingAsync(admin2);
        return t;
    }

    /// <summary>The given user approves every task in their inbox.</summary>
    public async Task ApproveAllPendingAsync(ApiUser approver)
    {
        var inbox = await approver.Get("/api/v1/wf/tasks?box=inbox");
        Assert.True(inbox.Status == HttpStatusCode.OK, inbox.ToString());
        foreach (var task in inbox.Data.GetProperty("items").EnumerateArray())
            await Ok(approver.Post($"/api/v1/wf/tasks/{task.GetProperty("taskId").GetInt64()}/act", new { action = "APPROVE" }), HttpStatusCode.OK);
    }

    public static async Task<ApiUser.Result> Ok(Task<ApiUser.Result> call, HttpStatusCode expected)
    {
        var r = await call;
        Assert.True(r.Status == expected, r.ToString());
        return r;
    }

    private static async Task<ApiUser> AdminAsync(ApiFactory api, string code, string userName)
    {
        var u = new ApiUser(api.CreateClient());
        Assert.Equal(HttpStatusCode.OK, (await u.Login(code, userName, Password)).Status);
        await u.ChangePassword(Password, NewPassword);
        await u.StepUp(NewPassword);
        return u;
    }

    public static async Task<long> CreateUser(ApiUser admin, string name, long le)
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

/// <summary>Scripted LLM provider for tests: records every call; <see cref="Handler"/> decides the answer per model.</summary>
public sealed class FakeLlm : ILlmProvider
{
    public sealed class TransientFailure() : Exception("simulated overload");
    public sealed class BadRequestFailure() : Exception("simulated invalid request");

    public string ProviderCode => "ANTHROPIC";
    public List<(string Model, LlmCall Call)> Calls { get; } = [];
    public Func<ModelBinding, LlmCall, int, LlmResult>? Handler { get; set; }

    public static LlmResult Text(string text, string model = "fake") =>
        new([new TextContent(text)], "end_turn", new LlmUsage(1000, 200, 0, 0), model);

    public static LlmResult ToolUse(string id, string wireName, string inputJson, string model = "fake") =>
        new([new OpaqueContent("ANTHROPIC", """{"type":"thinking","thinking":"","signature":"sig"}"""),
             new ToolUseContent(id, wireName, JsonDocument.Parse(inputJson).RootElement.Clone())], "tool_use", new LlmUsage(800, 50, 0, 0), model);

    /// <summary>ADR-100 live evaluation: when set, calls go to this real provider with the binding from <see cref="LiveBinding"/>
    /// (key and model from configuration) and are still recorded in <see cref="Calls"/>.</summary>
    public ILlmProvider? Live { get; set; }
    public Func<ModelBinding, ModelBinding>? LiveBinding { get; set; }

    public void Reset(Func<ModelBinding, LlmCall, int, LlmResult>? handler = null)
    {
        lock (Calls) Calls.Clear();
        Handler = handler;
    }

    public Task<LlmResult> CompleteAsync(ModelBinding model, LlmCall call, TimeSpan timeout, CancellationToken ct)
    {
        int n;
        lock (Calls) { Calls.Add((model.ModelKey, call)); n = Calls.Count; }
        if (Live is { } live) return live.CompleteAsync(LiveBinding?.Invoke(model) ?? model, call, timeout, ct);
        var h = Handler ?? ((m, _, _) => Text("Xin chào", m.ModelKey));
        return Task.FromResult(h(model, call, n));
    }

    public LlmErrorClass Classify(Exception ex) => Live is { } live ? live.Classify(ex) : ex switch
    {
        TransientFailure => LlmErrorClass.Transient,
        BadRequestFailure => LlmErrorClass.InvalidRequest,
        _ => LlmErrorClass.Unknown,
    };
}

/// <summary>Test stand-in for the e-mail queue: keeps the messages so tests can read reset links.</summary>
public sealed class CapturedMail : LandBase.Platform.Abstractions.IEmailQueue
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<LandBase.Platform.Abstractions.EmailMessage> sent = new();
    public void Enqueue(LandBase.Platform.Abstractions.EmailMessage message) => sent.Enqueue(message);
    public IReadOnlyList<LandBase.Platform.Abstractions.EmailMessage> To(string address) => sent.Where(m => m.To == address).ToList();
}

/// <summary>
/// Minimal clamd (INSTREAM) on a loopback port: reports files holding <see cref="Eicar"/> as infected, everything else as clean;
/// <see cref="Down"/> makes it drop connections to test the fail-closed path.
/// </summary>
public sealed class FakeClamd : IDisposable
{
    private readonly System.Net.Sockets.TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    /// <summary>Stand-in for a test signature (not the real EICAR string, so no local antivirus quarantines this file).</summary>
    public const string Eicar = "LANDBASE-TEST-MALWARE-MARKER";
    public volatile bool Down;
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    public FakeClamd()
    {
        listener.Start();
        _ = Task.Run(LoopAsync);
    }

    private async Task LoopAsync()
    {
        while (!stop.IsCancellationRequested)
        {
            System.Net.Sockets.TcpClient c;
            try { c = await listener.AcceptTcpClientAsync(stop.Token); } catch { return; }
            _ = Task.Run(async () =>
            {
                using (c)
                {
                    if (Down) return;
                    var s = c.GetStream();
                    // Command up to the NUL terminator: "zINSTREAM" (scan) or "zPING" (readiness, ADR-101).
                    var cmd = new StringBuilder();
                    var one = new byte[1];
                    while (await s.ReadAsync(one) == 1 && one[0] != 0) cmd.Append((char)one[0]);
                    if (cmd.ToString() == "zPING") { await s.WriteAsync("PONG\0"u8.ToArray()); return; }
                    var data = new MemoryStream();
                    var len = new byte[4];
                    while (true)
                    {
                        await s.ReadExactlyAsync(len);
                        var n = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(len);
                        if (n == 0) break;
                        var chunk = new byte[n];
                        await s.ReadExactlyAsync(chunk);
                        data.Write(chunk);
                    }
                    var infected = System.Text.Encoding.ASCII.GetString(data.ToArray()).Contains(Eicar);
                    await s.WriteAsync(System.Text.Encoding.ASCII.GetBytes(infected ? "stream: Eicar-Test-Signature FOUND\0" : "stream: OK\0"));
                }
            });
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        listener.Stop();
    }
}

/// <summary>Stands in for eSMS / Zalo OA: records each request (URL, headers, body) and answers like the real APIs.</summary>
public sealed class FakeProviders : HttpMessageHandler
{
    public sealed record Call(string Url, Dictionary<string, string> Headers, string Body);
    public System.Collections.Concurrent.ConcurrentQueue<Call> Calls { get; } = new();
    private int _refresh;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        Calls.Enqueue(new Call(request.RequestUri!.ToString(), request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value)), body));
        var url = request.RequestUri!.ToString();
        string json;
        if (url.Contains("esms.vn")) json = body.Contains("0900000000") ? """{"CodeResult":"104","ErrorMessage":"Brandname chua dang ky"}""" : """{"CodeResult":"100","SMSID":"esms-1"}""";
        else if (url.Contains("oauth.zaloapp.com"))
        {
            var n = Interlocked.Increment(ref _refresh);
            json = $$"""{"access_token":"at-{{n}}","refresh_token":"rt-{{n + 1}}","expires_in":"90000"}""";
        }
        else if (url.Contains("business.openapi.zalo.me")) json = """{"error":0,"message":"Success","data":{"msg_id":"zns-1"}}""";
        else return new HttpResponseMessage(HttpStatusCode.NotFound);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
    }
}


/// <summary>Deals scripted by a commission test for its own tenant (read-only stand-in for M09/M12/M06); other tenants get the real source.</summary>
public sealed class ScriptedAgencyDeals(LandBase.Modules.Agency.Commission.AgencyDealSource real, LandBase.Platform.Abstractions.IDataContextAccessor ctx,
    System.Collections.Concurrent.ConcurrentDictionary<long, List<LandBase.Modules.Agency.Commission.AgencyDeal>> scripts)
    : LandBase.Modules.Agency.Commission.IAgencyDealSource
{
    public Task<IReadOnlyList<LandBase.Modules.Agency.Commission.AgencyDeal>> DealsAsync(long? partnerId, CancellationToken ct = default)
    {
        if (ctx.Current.TenantId is { } t && scripts.TryGetValue(t, out var list))
        {
            lock (list)
                return Task.FromResult<IReadOnlyList<LandBase.Modules.Agency.Commission.AgencyDeal>>(
                    list.Where(d => partnerId is null || d.Facts.AgencyPartnerId == partnerId).ToList());
        }
        return real.DealsAsync(partnerId, ct);
    }
}
