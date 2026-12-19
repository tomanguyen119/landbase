using System.Net;
using System.Text.RegularExpressions;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.Platform.Documents;
using Microsoft.AspNetCore.HttpOverrides;
using Prometheus;

namespace LandBase.Api;

/// <summary>
/// Production operations (ADR-101), all opt-in through configuration so development and the test host behave exactly as before:
/// - ForwardedHeaders:KnownNetworks / KnownProxies – behind the Nginx reverse proxy the client IP (rate limits, sessions, share-link log) and
///   the scheme come from X-Forwarded-For / X-Forwarded-Proto, but only when the direct peer is one of these addresses;
/// - Observability:TrustRequestIdHeader – take the proxy's X-Request-Id as the correlation id (envelope traceId, audit CorrelationId, logs);
/// - Metrics:Port – Prometheus metrics on a separate port that the reverse proxy never exposes (0 = off);
/// - every request runs inside a log scope "CorrelationId", so JSON console logs (Logging__Console__FormatterName=json) can be joined
///   with Nginx access logs and with the traceId a user reports.
/// </summary>
internal static partial class Operations
{
    public const string RequestIdHeader = "X-Request-Id";

    [GeneratedRegex("^[A-Za-z0-9._-]{8,64}$")]
    private static partial Regex RequestIdPattern();

    private static readonly Gauge DependencyUp = Metrics.CreateGauge("landbase_dependency_up",
        "1 when the last readiness check reached the dependency, 0 when it failed (updated by GET /health/ready).", "dependency");

    public static void AddLandBaseOperations(this WebApplicationBuilder builder)
    {
        var networks = Split(builder.Configuration["ForwardedHeaders:KnownNetworks"]);
        var proxies = Split(builder.Configuration["ForwardedHeaders:KnownProxies"]);
        if (networks.Length + proxies.Length > 0)
            builder.Services.Configure<ForwardedHeadersOptions>(o =>
            {
                o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                o.ForwardLimit = 1;   // one trusted hop (Nginx); a client-supplied X-Forwarded-For chain is never believed
                o.KnownNetworks.Clear();
                o.KnownProxies.Clear();
                foreach (var n in networks) o.KnownNetworks.Add(ParseNetwork(n));
                foreach (var p in proxies) o.KnownProxies.Add(IPAddress.Parse(p));
            });
        var metricsPort = builder.Configuration.GetValue("Metrics:Port", 0);
        if (metricsPort > 0)
            builder.Services.AddMetricServer(o => o.Port = (ushort)metricsPort);   // own Kestrel listener, not reachable through the API port
    }

    public static void UseLandBaseOperations(this WebApplication app)
    {
        var config = app.Configuration;
        if (Split(config["ForwardedHeaders:KnownNetworks"]).Length + Split(config["ForwardedHeaders:KnownProxies"]).Length > 0)
            app.UseForwardedHeaders();
        var trustRequestId = config.GetValue("Observability:TrustRequestIdHeader", false);
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("LandBase.Request");
        app.Use(async (http, next) =>
        {
            if (trustRequestId && http.Request.Headers[RequestIdHeader].ToString() is { } id && RequestIdPattern().IsMatch(id))
                http.TraceIdentifier = id;
            // Set when the response starts: the exception handler clears headers set earlier.
            http.Response.OnStarting(() => { http.Response.Headers[RequestIdHeader] = http.TraceIdentifier; return Task.CompletedTask; });
            using (logger.BeginScope("CorrelationId:{CorrelationId}", http.TraceIdentifier))
                await next(http);
        });
    }

    /// <summary>
    /// Request counts / durations per route pattern (the endpoint label is read when the request completes, so it is the route template, not
    /// the raw path). Placed before the exception handler: inside it, a handled exception would be recorded as 200.
    /// </summary>
    public static void UseLandBaseHttpMetrics(this WebApplication app)
    {
        if (app.Configuration.GetValue("Metrics:Port", 0) > 0)
            app.UseHttpMetrics();   // exact status codes (few distinct values): alerts can tell 429 from 401
    }

    /// <summary>
    /// GET /health/ready: the runtime database account answers and is not over-privileged, the file store answers, and the malware scanner
    /// answers when one is configured. Anonymous, so it names components and states only – never hosts, keys or exception text.
    /// A scanner that is down does not make the API unready (uploads are refused, ADR-057; everything else works) – it is "degraded".
    /// </summary>
    public static void MapReadiness(WebApplication app, DatabaseOptions dbOptions)
    {
        app.MapGet("/health/ready", async (IServiceProvider sp, ILoggerFactory logs, CancellationToken ct) =>
        {
            var log = logs.CreateLogger("LandBase.Health");
            var checks = new Dictionary<string, string>();
            IReadOnlyList<string> excessive = [];
            async Task<bool> Probe(string name, Func<CancellationToken, Task> check)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                try { await check(timeout.Token); checks[name] = "ok"; DependencyUp.WithLabels(name).Set(1); return true; }
                catch (Exception e) when (!ct.IsCancellationRequested)
                {
                    log.LogWarning("Readiness check {Check} failed: {ErrorType}", name, e.GetType().Name);
                    checks[name] = "failed"; DependencyUp.WithLabels(name).Set(0); return false;
                }
            }

            var dbOk = await Probe("database", async t =>
                excessive = await new MigrationRunner(dbOptions, sp.GetRequiredService<ILogger<MigrationRunner>>()).CheckRuntimePrivilegesAsync(t));
            var storageOk = sp.GetService<IFileStorage>() is not IStorageHealth storage || await Probe("storage", storage.CheckAsync);
            if (sp.GetService<IMalwareScanner>() is ClamAvScanner clam) await Probe("malwareScanner", clam.PingAsync);
            else checks["malwareScanner"] = "not_configured";

            if (excessive.Count > 0)
                return Results.Json(new { status = "misconfigured", reason = "Runtime database account has excessive privileges", roles = excessive, checks },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            if (!dbOk || !storageOk) return Results.Json(new { status = "unavailable", checks }, statusCode: StatusCodes.Status503ServiceUnavailable);
            return Results.Ok(new { status = checks.ContainsValue("failed") ? "degraded" : "ready", checks });
        }).AllowAnonymous();
    }

    /// <summary>
    /// "--healthcheck [path]": container HEALTHCHECK for images without curl / a shell (chiseled). GET http://127.0.0.1:{first ASPNETCORE_HTTP_PORTS}{path}
    /// (default /health/live); exit 0 on 2xx, 1 otherwise. Runs before the web host is built, so it is cheap.
    /// </summary>
    public static async Task<int> HealthCheckAsync(string[] args)
    {
        var path = args.Length > 1 && args[1].StartsWith('/') ? args[1] : "/health/live";
        var port = (Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS") ?? "8080").Split(';', ',')[0].Trim();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        try { return (await http.GetAsync($"http://127.0.0.1:{port}{path}")).IsSuccessStatusCode ? 0 : 1; }
        catch (Exception) { return 1; }
    }

    private static string[] Split(string? value) =>
        (value ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static Microsoft.AspNetCore.HttpOverrides.IPNetwork ParseNetwork(string cidr)
    {
        var parts = cidr.Split('/');
        if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out var address) || !int.TryParse(parts[1], out var prefix))
            throw new InvalidOperationException($"ForwardedHeaders:KnownNetworks entry '{cidr}' is not a CIDR (e.g. 10.250.0.0/24).");
        return new Microsoft.AspNetCore.HttpOverrides.IPNetwork(address, prefix);
    }
}
