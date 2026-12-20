using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;

namespace LandBase.IntegrationTests;

/// <summary>Production operations (ADR-101): readiness with dependency states, correlation id from the reverse proxy.</summary>
[Collection(SqlCollection.Name)]
public sealed class OperationsTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";

    private static async Task<(HttpStatusCode Status, JsonElement Body, HttpResponseMessage Response)> GetJson(HttpClient http, string url,
        string? requestId = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (requestId is not null) req.Headers.TryAddWithoutValidation("X-Request-Id", requestId);
        var res = await http.SendAsync(req);
        return (res.StatusCode, JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.Clone(), res);
    }

    [SkippableFact]
    public async Task Readiness_reports_each_dependency_and_a_scanner_outage_is_degraded_not_unready()
    {
        Skip.IfNot(db.Available, Skip_);
        // The installer creates the document folder (deploy scripts); the test must not depend on an earlier upload having created it.
        Directory.CreateDirectory(db.Api.StorageRoot);
        var http = db.Api.CreateClient();
        var (status, body, _) = await GetJson(http, "/health/ready");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("ready", body.GetProperty("status").GetString());
        var checks = body.GetProperty("checks");
        Assert.Equal("ok", checks.GetProperty("database").GetString());
        Assert.Equal("ok", checks.GetProperty("storage").GetString());
        Assert.Equal("ok", checks.GetProperty("malwareScanner").GetString());
        // Anonymous endpoint: states only, never a host, a path or an exception text.
        Assert.DoesNotContain(db.Api.StorageRoot, body.ToString());
        Assert.DoesNotContain("127.0.0.1", body.ToString());

        db.Api.Clamd.Down = true;
        try
        {
            (status, body, _) = await GetJson(http, "/health/ready");
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal("degraded", body.GetProperty("status").GetString());
            Assert.Equal("failed", body.GetProperty("checks").GetProperty("malwareScanner").GetString());
        }
        finally { db.Api.Clamd.Down = false; }
    }

    [SkippableFact]
    public async Task Readiness_is_unavailable_when_the_file_store_is_missing()
    {
        Skip.IfNot(db.Available, Skip_);
        using var broken = db.Api.WithWebHostBuilder(b => b.UseSetting("Documents:LocalRoot", Path.Combine(Path.GetTempPath(), "lb-missing-" + Guid.NewGuid().ToString("N"))));
        var (status, body, _) = await GetJson(broken.CreateClient(), "/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal("unavailable", body.GetProperty("status").GetString());
        Assert.Equal("failed", body.GetProperty("checks").GetProperty("storage").GetString());
        Assert.Equal("ok", body.GetProperty("checks").GetProperty("database").GetString());
    }

    [SkippableFact]
    public async Task Request_id_from_the_proxy_becomes_the_trace_id_only_when_trusted_and_well_formed()
    {
        Skip.IfNot(db.Available, Skip_);
        const string id = "a1b2c3d4e5f60718293a4b5c6d7e8f90";
        // Default: a client cannot choose the trace id; the server's own id is echoed in X-Request-Id and in the envelope.
        var (_, body, res) = await GetJson(db.Api.CreateClient(), "/api/v1/core/rules/definitions", id);
        var own = res.Headers.GetValues("X-Request-Id").Single();
        Assert.NotEqual(id, own);
        Assert.Equal(own, body.GetProperty("traceId").GetString());

        using var proxied = db.Api.WithWebHostBuilder(b => b.UseSetting("Observability:TrustRequestIdHeader", "true"));
        var http = proxied.CreateClient();
        (_, body, res) = await GetJson(http, "/api/v1/core/rules/definitions", id);
        Assert.Equal(id, body.GetProperty("traceId").GetString());
        Assert.Equal(id, res.Headers.GetValues("X-Request-Id").Single());
        // Malformed values (too short, spaces, injection attempts) are ignored.
        foreach (var bad in new[] { "short", "has space in it 123", "abc\";drop--12345" })
        {
            (_, body, _) = await GetJson(http, "/api/v1/core/rules/definitions", bad);
            Assert.NotEqual(bad, body.GetProperty("traceId").GetString());
        }
    }
}
