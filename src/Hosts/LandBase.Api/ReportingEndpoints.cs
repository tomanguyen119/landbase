using LandBase.Modules.Reporting;

namespace LandBase.Api;

/// <summary>/api/v1/rpt – executive dashboard (07, ADR-025).</summary>
internal static class ReportingEndpoints
{
    public static void Map(WebApplication app)
    {
        var rpt = app.MapGroup("/api/v1/rpt");
        rpt.MapGet("/dashboard", async (long? projectId, DateOnly? from, DateOnly? to, HttpContext http, DashboardService svc) =>
            Envelope.Ok(http, await svc.GetAsync(projectId, from, to, http.RequestAborted)));
    }
}
