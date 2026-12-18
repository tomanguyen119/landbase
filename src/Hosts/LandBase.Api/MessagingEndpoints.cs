using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.Platform.Notifications;
using Dapper;

namespace LandBase.Api;

/// <summary>/api/v1/core/messaging – SMS / Zalo OA connection (ADR-064): status (never the keys), send log, a test message.</summary>
internal static class MessagingEndpoints
{
    public sealed record TestMessageBody(string? Channel, string? Phone, string? Text, string? TemplateId, Dictionary<string, string>? TemplateData);
    public sealed record MessageLogRow(long Id, string Channel, string PhoneMasked, string? TemplateCode, string Status, string? ProviderMessageId,
        string? Error, string? SourceType, long? SourceId, long? SentBy, DateTime CreatedAt);

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/v1/core/messaging");
        g.MapGet("/channels", (HttpContext http, IPermissionChecker permissions, IMessageGateway gateway) =>
        {
            permissions.Ensure(PlatformPermissions.MessagingManage);
            return Envelope.Ok(http, gateway.Channels());
        });
        g.MapGet("/log", async (HttpContext http, IPermissionChecker permissions, IDbSession db) =>
        {
            permissions.Ensure(PlatformPermissions.MessagingManage);
            return Envelope.Ok(http, (await db.Connection.QueryAsync<MessageLogRow>("""
                SELECT TOP (100) Id, Channel, PhoneMasked, TemplateCode, Status, ProviderMessageId, Error, SourceType, SourceId, SentBy, CreatedAt
                FROM core.MessageLog ORDER BY Id DESC;
                """, transaction: db.Transaction)).ToList());
        });
        g.MapPost("/test", async (TestMessageBody body, HttpContext http, IPermissionChecker permissions, IMessageGateway gateway, IAuditLog audit) =>
        {
            permissions.Ensure(PlatformPermissions.MessagingManage);
            var result = await gateway.SendAsync(new OutboundMessage(body.Channel ?? "", body.Phone ?? "", body.Text, body.TemplateId, body.TemplateData,
                "MessagingTest"), http.RequestAborted);
            await audit.WriteAsync("MESSAGE_TEST", "core.MessageLog", null, after: new { body.Channel, result.Sent }, ct: http.RequestAborted);
            return Envelope.Ok(http, result);
        });

        // Automated messages (ADR-066): settings per code, and a person-started run (each target still gets one message at most).
        var a = app.MapGroup("/api/v1/core/automations");
        a.MapGet("", async (HttpContext http, MessageAutomationService svc) => Envelope.Ok(http, await svc.ListAsync(http.RequestAborted)));
        a.MapPut("/{code}", async (string code, SaveAutomationRequest body, HttpContext http, MessageAutomationService svc) =>
            Envelope.Ok(http, await svc.SaveAsync(code, body, http.RequestAborted)));
        a.MapPost("/{code}/run", async (string code, HttpContext http, MessageAutomationService svc) =>
            Envelope.Ok(http, await svc.RunNowAsync(code, http.RequestAborted)));
    }
}
