using LandBase.Modules.Budget;

namespace LandBase.Api;

/// <summary>/api/v1/bud – project budget versions (workflow BUDGET) and budget versus purchase commitments (ADR-032).</summary>
internal static class BudgetEndpoints
{
    public static void Map(WebApplication app)
    {
        var bud = app.MapGroup("/api/v1/bud");

        bud.MapGet("/budgets", async (long? projectId, string? status, HttpContext http, BudgetService svc) =>
            Envelope.Ok(http, await svc.ListAsync(projectId, status, http.RequestAborted)));
        // ADR-105: cost-code lookup for the pickers (code + description only).
        bud.MapGet("/cost-codes", async (long? projectId, string? q, HttpContext http, BudgetService svc) =>
            Envelope.Ok(http, await svc.LookupCostCodesAsync(projectId, q, http.RequestAborted)));
        bud.MapGet("/budgets/{id:long}", async (long id, HttpContext http, BudgetService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        bud.MapPost("/budgets", async (BudgetInput body, HttpContext http, BudgetService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/bud/budgets/{r.Id}", r);
        }).RequiresModuleEnabled("budget");
        bud.MapPut("/budgets/{id:long}", async (long id, BudgetInput body, HttpContext http, BudgetService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));
        bud.MapPost("/budgets/{id:long}/submit", async (long id, BudgetActionRequest body, HttpContext http, BudgetService svc) =>
            Envelope.Ok(http, await svc.SubmitAsync(id, body, http.RequestAborted)));
        bud.MapPost("/budgets/{id:long}/cancel", async (long id, BudgetActionRequest body, HttpContext http, BudgetService svc) =>
            Envelope.Ok(http, await svc.CancelAsync(id, body, http.RequestAborted)));
        bud.MapGet("/projects/{projectId:long}/comparison", async (long projectId, HttpContext http, BudgetService svc) =>
            Envelope.Ok(http, await svc.CompareAsync(projectId, http.RequestAborted)));
    }
}
