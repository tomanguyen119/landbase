using LandBase.Platform.Notifications;

namespace LandBase.Api;

/// <summary>/api/v1/automation – tenant-configured automation rules (ADR-081). Permission checks are in <see cref="AutomationRuleService"/>.</summary>
internal static class AutomationEndpoints
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/v1/automation");
        g.MapGet("/catalog", (HttpContext http, AutomationRuleService svc) => Envelope.Ok(http, svc.Catalog()));
        g.MapGet("/templates", async (HttpContext http, AutomationRuleService svc) => Envelope.Ok(http, await svc.TemplatesAsync(http.RequestAborted)));
        g.MapGet("/rules", async (string? status, HttpContext http, AutomationRuleService svc) =>
            Envelope.Ok(http, await svc.ListAsync(status, http.RequestAborted)));
        g.MapGet("/rules/{id:long}", async (long id, HttpContext http, AutomationRuleService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapPost("/rules", async (SaveAutomationRuleRequest body, HttpContext http, AutomationRuleService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/automation/rules/{r.Id}", r);
        });
        g.MapPut("/rules/{id:long}", async (long id, SaveAutomationRuleRequest body, HttpContext http, AutomationRuleService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));
        g.MapPost("/rules/{id:long}/submit", async (long id, HttpContext http, AutomationRuleService svc) =>
            Envelope.Ok(http, await svc.SubmitAsync(id, http.RequestAborted)));
        g.MapPost("/rules/{id:long}/activate", async (long id, HttpContext http, AutomationRuleService svc) =>
            Envelope.Ok(http, await svc.ActivateAsync(id, http.RequestAborted)));
        g.MapPost("/rules/{id:long}/reject", async (long id, RejectAutomationRequest body, HttpContext http, AutomationRuleService svc) =>
            Envelope.Ok(http, await svc.RejectAsync(id, body, http.RequestAborted)));
        g.MapPost("/rules/{id:long}/pause", async (long id, HttpContext http, AutomationRuleService svc) =>
            Envelope.Ok(http, await svc.PauseAsync(id, http.RequestAborted)));
        g.MapPost("/rules/{id:long}/resume", async (long id, HttpContext http, AutomationRuleService svc) =>
            Envelope.Ok(http, await svc.ResumeAsync(id, http.RequestAborted)));
        g.MapPost("/rules/{id:long}/dry-run", async (long id, int? days, HttpContext http, AutomationRuleService svc) =>
            Envelope.Ok(http, await svc.DryRunAsync(id, days ?? 30, http.RequestAborted)));
        // ADR-096 (BQ-174): tenant quiet hours / hourly message cap, inside hard bounds.
        g.MapGet("/settings/sending", async (HttpContext http, AutomationSendingSettingsService svc) => Envelope.Ok(http, await svc.GetAsync(http.RequestAborted)));
        g.MapPut("/settings/sending", async (AutomationSendingSettingsService.Request body, HttpContext http, AutomationSendingSettingsService svc) =>
            Envelope.Ok(http, await svc.SaveAsync(body, http.RequestAborted)));
        g.MapGet("/executions", async (long? ruleId, string? status, int? take, HttpContext http, AutomationRuleService svc) =>
            Envelope.Ok(http, await svc.ExecutionsAsync(ruleId, status, take ?? 100, http.RequestAborted)));
    }
}
