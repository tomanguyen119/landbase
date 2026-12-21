using LandBase.Modules.Procurement;

namespace LandBase.Api;

/// <summary>/api/v1/pur – contractor contracts (ADR-118): BOQ, variation orders, work acceptance, payment certificates, settlement.</summary>
internal static class ContractorContractEndpoints
{
    public static void Map(WebApplication app)
    {
        var pur = app.MapGroup("/api/v1/pur");
        pur.MapGet("/contracts", async (long? projectId, long? supplierId, string? status, string? q, HttpContext http, ContractorContractService svc) =>
            Envelope.Ok(http, await svc.ListAsync(projectId, supplierId, status, q, http.RequestAborted)));
        pur.MapGet("/contracts/{id:long}", async (long id, HttpContext http, ContractorContractService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        pur.MapPost("/contracts", async (ContractorContractInput body, HttpContext http, ContractorContractService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/pur/contracts/{r.Id}", r);
        }).RequiresModuleEnabled("procurement");
        pur.MapPut("/contracts/{id:long}", async (long id, ContractorContractInput body, HttpContext http, ContractorContractService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));

        void Action(string path, Func<ContractorContractService, long, ContractActionRequest, CancellationToken, Task<ContractorContractDto>> act) =>
            pur.MapPost(path, async (long id, ContractActionRequest body, HttpContext http, ContractorContractService svc) =>
                Envelope.Ok(http, await act(svc, id, body, http.RequestAborted))).RequireIdempotencyKey();
        Action("/contracts/{id:long}/activate", (s, id, b, ct) => s.ActivateAsync(id, b, ct));
        Action("/contracts/{id:long}/cancel", (s, id, b, ct) => s.CancelAsync(id, b, ct));
        Action("/contracts/{id:long}/settlement/request", (s, id, b, ct) => s.RequestSettlementAsync(id, b, ct));
        Action("/contracts/{id:long}/settlement/approve", (s, id, b, ct) => s.ApproveSettlementAsync(id, b, ct));
        Action("/contracts/{id:long}/settlement/return", (s, id, b, ct) => s.ReturnSettlementAsync(id, b, ct));
        Action("/variations/{id:long}/approve", (s, id, b, ct) => s.ApproveVariationAsync(id, b, ct));
        Action("/variations/{id:long}/reject", (s, id, b, ct) => s.RejectVariationAsync(id, b, ct));
        Action("/variations/{id:long}/cancel", (s, id, b, ct) => s.CancelVariationAsync(id, b, ct));
        Action("/acceptances/{id:long}/approve", (s, id, b, ct) => s.ApproveAcceptanceAsync(id, b, ct));
        Action("/acceptances/{id:long}/cancel", (s, id, b, ct) => s.CancelAcceptanceAsync(id, b, ct));
        Action("/certificates/{id:long}/approve", (s, id, b, ct) => s.ApproveCertificateAsync(id, b, ct));
        Action("/certificates/{id:long}/cancel", (s, id, b, ct) => s.CancelCertificateAsync(id, b, ct));

        pur.MapPost("/contracts/{id:long}/variations", async (long id, VariationInput body, HttpContext http, ContractorContractService svc) =>
            Envelope.Created(http, $"/api/v1/pur/contracts/{id}", await svc.CreateVariationAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();
        pur.MapPost("/contracts/{id:long}/acceptances", async (long id, AcceptanceInput body, HttpContext http, ContractorContractService svc) =>
            Envelope.Created(http, $"/api/v1/pur/contracts/{id}", await svc.CreateAcceptanceAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();
        pur.MapPost("/contracts/{id:long}/certificates", async (long id, CertificateInput body, HttpContext http, ContractorContractService svc) =>
            Envelope.Created(http, $"/api/v1/pur/contracts/{id}", await svc.CreateCertificateAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();
    }
}
