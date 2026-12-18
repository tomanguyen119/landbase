using LandBase.Modules.Agency;

namespace LandBase.Api;

/// <summary>/api/v1/agy – agency partners, distribution contracts and allocations (06 §3, ADR-024). The agency portal (/api/v1/agency) is not open yet.</summary>
internal static class AgencyEndpoints
{
    public static void Map(WebApplication app)
    {
        var agy = app.MapGroup("/api/v1/agy");

        agy.MapGet("/partners", async (string? status, string? q, int? page, int? pageSize, HttpContext http, PartnerService svc) =>
            Envelope.Ok(http, await svc.ListAsync(status, q, page ?? 1, pageSize ?? 50, http.RequestAborted)));
        agy.MapGet("/partners/{id:long}", async (long id, HttpContext http, PartnerService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        agy.MapPost("/partners", async (PartnerRequest body, HttpContext http, PartnerService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/agy/partners/{r.Id}", r);
        });
        agy.MapPut("/partners/{id:long}", async (long id, PartnerRequest body, HttpContext http, PartnerService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));
        agy.MapPost("/partners/{id:long}/activate", async (long id, PartnerActionRequest body, HttpContext http, PartnerService svc) =>
            Envelope.Ok(http, await svc.ActivateAsync(id, body, http.RequestAborted)));
        agy.MapPost("/partners/{id:long}/suspend", async (long id, PartnerActionRequest body, HttpContext http, PartnerService svc) =>
            Envelope.Ok(http, await svc.SuspendAsync(id, body, http.RequestAborted)));
        agy.MapPost("/partners/{id:long}/terminate", async (long id, PartnerActionRequest body, HttpContext http, PartnerService svc) =>
            Envelope.Ok(http, await svc.TerminateAsync(id, body, http.RequestAborted)));

        agy.MapGet("/contracts", async (long? partnerId, long? projectId, string? status, int? page, int? pageSize, HttpContext http, DistributionService svc) =>
            Envelope.Ok(http, await svc.ListAsync(partnerId, projectId, status, page ?? 1, pageSize ?? 50, http.RequestAborted)));
        agy.MapGet("/contracts/{id:long}", async (long id, HttpContext http, DistributionService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        agy.MapPost("/contracts", async (AgencyContractRequest body, HttpContext http, DistributionService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/agy/contracts/{r.Id}", r);
        });
        agy.MapPut("/contracts/{id:long}", async (long id, AgencyContractRequest body, HttpContext http, DistributionService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));
        foreach (var (path, act) in new (string, Func<DistributionService, long, ContractActionRequest, CancellationToken, Task<AgencyContractDto>>)[]
                 {
                     ("submit", (s, id, b, ct) => s.SubmitAsync(id, b, ct)), ("cancel", (s, id, b, ct) => s.CancelAsync(id, b, ct)),
                     ("suspend", (s, id, b, ct) => s.SuspendAsync(id, b, ct)), ("resume", (s, id, b, ct) => s.ResumeAsync(id, b, ct)),
                     ("terminate", (s, id, b, ct) => s.TerminateAsync(id, b, ct)),
                 })
            agy.MapPost($"/contracts/{{id:long}}/{path}", async (long id, ContractActionRequest body, HttpContext http, DistributionService svc) =>
                Envelope.Ok(http, await act(svc, id, body, http.RequestAborted)));
        agy.MapPost("/contracts/{id:long}/allocations", async (long id, AllocationRequest body, HttpContext http, DistributionService svc) =>
            Envelope.Ok(http, await svc.AllocateAsync(id, body, http.RequestAborted)));
        agy.MapPost("/allocations/{id:long}/revoke", async (long id, RevokeRequest body, HttpContext http, DistributionService svc) =>
            Envelope.Ok(http, await svc.RevokeAsync(id, body, http.RequestAborted)));
    }
}
