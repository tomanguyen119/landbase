using LandBase.Modules.Construction;

namespace LandBase.Api;

/// <summary>/api/v1/ops – construction milestones: plan, report with the acceptance record, confirm by a second person (ADR-034).</summary>
internal static class ConstructionEndpoints
{
    public static void Map(WebApplication app)
    {
        var ops = app.MapGroup("/api/v1/ops");

        ops.MapGet("/milestones", async (long? projectId, string? status, HttpContext http, MilestoneService svc) =>
            Envelope.Ok(http, await svc.ListAsync(projectId, status, http.RequestAborted)));
        ops.MapGet("/milestones/{id:long}", async (long id, HttpContext http, MilestoneService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        ops.MapPost("/milestones", async (MilestoneInput body, HttpContext http, MilestoneService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/ops/milestones/{r.Id}", r);
        }).RequiresModuleEnabled("construction");
        ops.MapPut("/milestones/{id:long}", async (long id, MilestoneInput body, HttpContext http, MilestoneService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));
        ops.MapPost("/milestones/{id:long}/report", async (long id, MilestoneReport body, HttpContext http, MilestoneService svc) =>
            Envelope.Ok(http, await svc.ReportAsync(id, body, http.RequestAborted)));
        ops.MapPost("/milestones/{id:long}/confirm", async (long id, MilestoneAction body, HttpContext http, MilestoneService svc) =>
            Envelope.Ok(http, await svc.ConfirmAsync(id, body, http.RequestAborted)));
        ops.MapPost("/milestones/{id:long}/send-back", async (long id, MilestoneAction body, HttpContext http, MilestoneService svc) =>
            Envelope.Ok(http, await svc.SendBackAsync(id, body, http.RequestAborted)));
        ops.MapPost("/milestones/{id:long}/cancel", async (long id, MilestoneAction body, HttpContext http, MilestoneService svc) =>
            Envelope.Ok(http, await svc.CancelAsync(id, body, http.RequestAborted)));

        // LD-026: milestone code → CONSTRUCTION status of the units in a scope (applied when the milestone is confirmed).
        ops.MapGet("/milestone-maps", async (long projectId, HttpContext http, MilestoneStatusMapService svc) =>
            Envelope.Ok(http, await svc.ListAsync(projectId, http.RequestAborted)));
        ops.MapPost("/milestone-maps", async (MilestoneStatusMapInput body, HttpContext http, MilestoneStatusMapService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/ops/milestone-maps/{r.Id}", r);
        });
        ops.MapPut("/milestone-maps/{id:long}", async (long id, MilestoneStatusMapUpdate body, HttpContext http, MilestoneStatusMapService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));
    }
}
