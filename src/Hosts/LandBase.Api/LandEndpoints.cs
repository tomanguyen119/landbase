using LandBase.Modules.Land;

namespace LandBase.Api;

/// <summary>/api/v1/land – parcels (second-person legal verification); /api/v1/ivm – investment cases (workflow INVESTMENT_CASE) (ADR-035).</summary>
internal static class LandEndpoints
{
    public static void Map(WebApplication app)
    {
        var land = app.MapGroup("/api/v1/land");
        land.MapGet("/parcels", async (string? legalStatus, long? projectId, string? q, HttpContext http, ParcelService svc) =>
            Envelope.Ok(http, await svc.ListAsync(legalStatus, projectId, q, http.RequestAborted)));
        land.MapGet("/parcels/{id:long}", async (long id, HttpContext http, ParcelService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        land.MapPost("/parcels", async (ParcelInput body, HttpContext http, ParcelService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/land/parcels/{r.Id}", r);
        });
        land.MapPut("/parcels/{id:long}", async (long id, ParcelInput body, HttpContext http, ParcelService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));
        land.MapPost("/parcels/{id:long}/verify", async (long id, ParcelAction body, HttpContext http, ParcelService svc) =>
            Envelope.Ok(http, await svc.VerifyAsync(id, body, http.RequestAborted)));
        land.MapPost("/parcels/{id:long}/dispute", async (long id, ParcelAction body, HttpContext http, ParcelService svc) =>
            Envelope.Ok(http, await svc.MarkDisputedAsync(id, body, http.RequestAborted)));

        var ivm = app.MapGroup("/api/v1/ivm");
        ivm.MapGet("/cases", async (string? status, HttpContext http, InvestmentService svc) => Envelope.Ok(http, await svc.ListAsync(status, http.RequestAborted)));
        ivm.MapGet("/cases/{id:long}", async (long id, HttpContext http, InvestmentService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        ivm.MapPost("/cases", async (CaseInput body, HttpContext http, InvestmentService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/ivm/cases/{r.Id}", r);
        });
        ivm.MapPut("/cases/{id:long}", async (long id, CaseInput body, HttpContext http, InvestmentService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));
        ivm.MapPost("/cases/{id:long}/submit", async (long id, CaseAction body, HttpContext http, InvestmentService svc) =>
            Envelope.Ok(http, await svc.SubmitAsync(id, body, http.RequestAborted)));
        ivm.MapPost("/cases/{id:long}/cancel", async (long id, CaseAction body, HttpContext http, InvestmentService svc) =>
            Envelope.Ok(http, await svc.CancelAsync(id, body, http.RequestAborted)));
    }
}
