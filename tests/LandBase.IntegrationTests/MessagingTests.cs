using System.Net;
using Dapper;
using Microsoft.Data.SqlClient;

namespace LandBase.IntegrationTests;

/// <summary>
/// Sprint 66 (ADR-064): SMS (eSMS) and Zalo OA ZNS are connected by configuration only; keys never leave the server; every send is logged with a
/// masked phone and no content; the Zalo refresh token is rotated and kept encrypted.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class MessagingTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;

    [SkippableFact]
    public async Task Sms_and_Zalo_messages_go_through_the_configured_providers_and_are_logged_without_content()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var role = (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code = "MSG_ADMIN", name = "Kết nối tin nhắn",
            permissions = new[] { "core.messaging.manage" } }), Created)).Id;
        var id = await TenantScenario.CreateUser(t.Admin, "ops", t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
            new { roleId = role, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var ops = await t.SignInAsync(Api, "ops");
        var maker = await t.SignInAsync(Api, "maker");

        Assert.Equal("FORBIDDEN", (await maker.Get("/api/v1/core/messaging/channels")).ErrorCode);
        var channels = await TenantScenario.Ok(ops.Get("/api/v1/core/messaging/channels"), Ok);
        var text = channels.Body.GetRawText();
        Assert.Contains("\"configured\":true", text);
        foreach (var secret in new[] { "test-esms-key", "test-esms-secret", "test-zalo-secret", "rt-initial" }) Assert.DoesNotContain(secret, text);

        // SMS through eSMS: local number, keys in the body sent to the provider only.
        var sms = await TenantScenario.Ok(ops.Post("/api/v1/core/messaging/test", new { channel = "SMS", phone = "+84 912 345 678", text = "Ma xac nhan 123456" }), Ok);
        Assert.True(sms.Data.GetProperty("sent").GetBoolean());
        var call = Api.Providers.Calls.Last(c => c.Url.Contains("esms.vn"));
        Assert.Contains("\"Phone\":\"0912345678\"", call.Body);
        Assert.Contains("\"Brandname\":\"LANDBASE\"", call.Body);
        // A provider refusal is reported, not thrown.
        var refused = await TenantScenario.Ok(ops.Post("/api/v1/core/messaging/test", new { channel = "SMS", phone = "0900000000", text = "x" }), Ok);
        Assert.False(refused.Data.GetProperty("sent").GetBoolean());
        Assert.Contains("104", refused.Data.GetProperty("error").GetString());
        Assert.Equal("VALIDATION_ERROR", (await ops.Post("/api/v1/core/messaging/test", new { channel = "SMS", phone = "12", text = "x" })).ErrorCode);

        // Zalo ZNS: token obtained with the refresh token (secret in a header), template message with the access token, 84… number.
        var zalo = await TenantScenario.Ok(ops.Post("/api/v1/core/messaging/test", new
        {
            channel = "ZALO", phone = "0912345678", templateId = "231234",
            templateData = new Dictionary<string, string> { ["customer_name"] = "Nguyễn Văn A", ["due_date"] = "25/12/2026" },
        }), Ok);
        Assert.True(zalo.Data.GetProperty("sent").GetBoolean());
        var oauth = Api.Providers.Calls.Last(c => c.Url.Contains("oauth.zaloapp.com"));
        Assert.Equal("test-zalo-secret", oauth.Headers["secret_key"]);
        var zns = Api.Providers.Calls.Last(c => c.Url.Contains("business.openapi.zalo.me"));
        Assert.StartsWith("at-", zns.Headers["access_token"]);
        Assert.Contains("\"phone\":\"84912345678\"", zns.Body);
        Assert.Equal("VALIDATION_ERROR", (await ops.Post("/api/v1/core/messaging/test", new { channel = "ZALO", phone = "0912345678" })).ErrorCode);

        var log = await TenantScenario.Ok(ops.Get("/api/v1/core/messaging/log"), Ok);
        var logText = log.Body.GetRawText();
        Assert.Equal(3, log.Data.GetArrayLength());
        Assert.DoesNotContain("0912345678", logText);
        Assert.DoesNotContain("Ma xac nhan", logText);

        await using var sys = new SqlConnection(db.AdminDbConnectionString);
        var stored = await sys.QuerySingleAsync<(byte[] A, byte[] R)>("SELECT AccessTokenEnc, RefreshTokenEnc FROM core.IntegrationToken WHERE Provider = 'ZALO_OA'");
        Assert.DoesNotContain("rt-", System.Text.Encoding.UTF8.GetString(stored.R));   // encrypted at rest
    }
}
