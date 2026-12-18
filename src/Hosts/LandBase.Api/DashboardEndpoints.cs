using LandBase.Modules.Reporting;

namespace LandBase.Api;

/// <summary>/api/v1/rpt/dashboards – dynamic dashboards (ADR-077): layout CRUD by the owner, templates, duplicate, viewer-scoped widget data.</summary>
internal static class DashboardEndpoints
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/v1/rpt/dashboards");
        g.MapGet("", async (HttpContext http, DynamicDashboardService svc) => Envelope.Ok(http, await svc.ListAsync(http.RequestAborted)));
        g.MapGet("/templates", (HttpContext http, DynamicDashboardService svc) => Envelope.Ok(http, svc.Templates()));
        // ADR-096: roles and departments a dashboard can be shared with (people come from /core/user-directory).
        g.MapGet("/share-targets", async (HttpContext http, DynamicDashboardService svc) => Envelope.Ok(http, await svc.ShareTargetsAsync(http.RequestAborted)));
        g.MapGet("/home", async (HttpContext http, DynamicDashboardService svc) =>
            Envelope.Ok(http, new { dashboardId = await svc.HomeAsync(http.RequestAborted) }));
        g.MapPut("/home", async (DashboardHomeRequest body, HttpContext http, DynamicDashboardService svc) =>
            Envelope.Ok(http, new { dashboardId = await svc.SetHomeAsync(body, http.RequestAborted) }));
        g.MapPost("/preview", async (DashboardPreviewRequest body, HttpContext http, DynamicDashboardService svc) =>
            Envelope.Ok(http, await svc.PreviewAsync(body, http.RequestAborted)));
        g.MapPost("", async (DashboardRequest body, HttpContext http, DynamicDashboardService svc) =>
        {
            var d = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/rpt/dashboards/{d.Id}", d);
        });
        g.MapPost("/from-template", async (DashboardCopyRequest body, HttpContext http, DynamicDashboardService svc) =>
        {
            var d = await svc.FromTemplateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/rpt/dashboards/{d.Id}", d);
        });
        g.MapGet("/{id:long}", async (long id, HttpContext http, DynamicDashboardService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapPut("/{id:long}", async (long id, DashboardRequest body, HttpContext http, DynamicDashboardService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body with { RowVersion = body.RowVersion ?? ProjectEndpoints.IfMatch(http) }, http.RequestAborted)));
        g.MapDelete("/{id:long}", async (long id, string? rowVersion, HttpContext http, DynamicDashboardService svc) =>
        {
            await svc.DeleteAsync(id, rowVersion ?? ProjectEndpoints.IfMatch(http), http.RequestAborted);
            return Envelope.Ok(http, new { id, deleted = true });
        });
        g.MapPost("/{id:long}/duplicate", async (long id, DashboardCopyRequest body, HttpContext http, DynamicDashboardService svc) =>
        {
            var d = await svc.DuplicateAsync(id, body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/rpt/dashboards/{d.Id}", d);
        });
        g.MapGet("/{id:long}/widgets/{widgetId:long}/data", async (long id, long widgetId, DateOnly? from, DateOnly? to, long? projectId,
                long? legalEntityId, HttpContext http, DynamicDashboardService svc) =>
            Envelope.Ok(http, await svc.DataAsync(id, widgetId, new DashboardFilter(from, to, projectId, legalEntityId), http.RequestAborted)));
        g.MapGet("/{id:long}/widgets/{widgetId:long}/export.csv", async (long id, long widgetId, DateOnly? from, DateOnly? to, long? projectId,
            long? legalEntityId, bool? withCodes, HttpContext http, DynamicDashboardService svc) =>
        {
            var f = await svc.ExportCsvAsync(id, widgetId, new DashboardFilter(from, to, projectId, legalEntityId), http.RequestAborted, withCodes == true);
            return Results.File(f.Content, "text/csv; charset=utf-8", f.FileName);
        });
    }
}
