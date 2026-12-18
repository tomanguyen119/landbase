using LandBase.Modules.Contract;
using LandBase.Platform.Abstractions;

namespace LandBase.Api;

/// <summary>/api/v1/ctr – contract templates and sale contracts, slice 1 (06 §3.11, ADR-020).</summary>
internal static class ContractEndpoints
{
    public static void Map(WebApplication app)
    {
        var ctr = app.MapGroup("/api/v1/ctr");

        ctr.MapGet("/templates", async (string? contractKind, string? status, long? projectId, int? page, int? pageSize, HttpContext http, TemplateService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new TemplateListQuery(contractKind, status, projectId, page ?? 1, pageSize ?? 50), http.RequestAborted)));
        ctr.MapGet("/templates/{id:long}", async (long id, HttpContext http, TemplateService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        ctr.MapPost("/templates", async (TemplateRequest body, HttpContext http, TemplateService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/ctr/templates/{r.Id}", r);
        });
        ctr.MapPost("/templates/{id:long}/submit", async (long id, TemplateActionRequest body, HttpContext http, TemplateService svc) =>
            Envelope.Ok(http, await svc.SubmitAsync(id, body, http.RequestAborted)));
        ctr.MapPost("/templates/{id:long}/discard", async (long id, TemplateActionRequest body, HttpContext http, TemplateService svc) =>
            Envelope.Ok(http, await svc.DiscardAsync(id, body, http.RequestAborted)));
        ctr.MapPost("/templates/{id:long}/retire", async (long id, TemplateActionRequest body, HttpContext http, TemplateService svc) =>
            Envelope.Ok(http, await svc.RetireAsync(id, body, http.RequestAborted)));

        ctr.MapGet("/contracts", async (long? transactionId, long? projectId, string? status, int? page, int? pageSize, HttpContext http, ContractService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new ContractListQuery(transactionId, projectId, status, page ?? 1, pageSize ?? 50,
                CustomFieldFilterParser.Parse(http.Request.Query.Select(kv => new KeyValuePair<string, string?>(kv.Key, kv.Value.ToString())))), http.RequestAborted)));
        ctr.MapGet("/contracts/{id:long}", async (long id, HttpContext http, ContractService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        ctr.MapPost("/contracts", async (ContractCreateRequest body, HttpContext http, ContractService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/ctr/contracts/{r.Id}", r);
        }).RequireIdempotencyKey();
        ctr.MapPost("/contracts/{id:long}/versions", async (long id, ContractVersionRequest body, HttpContext http, ContractService svc) =>
            Envelope.Ok(http, await svc.NewVersionAsync(id, body, http.RequestAborted)));
        ctr.MapPost("/contracts/{id:long}/checks/run", async (long id, ContractRunChecksRequest body, HttpContext http, ContractService svc) =>
            Envelope.Ok(http, await svc.RunChecksAsync(id, body, http.RequestAborted)));
        ctr.MapPost("/contracts/{id:long}/legal-review", async (long id, ContractLegalReviewRequest body, HttpContext http, ContractService svc) =>
            Envelope.Ok(http, await svc.LegalReviewAsync(id, body, http.RequestAborted)));
        ctr.MapPost("/contracts/{id:long}/record-signed", async (long id, ContractRecordSignedRequest body, HttpContext http, ContractService svc) =>
            Envelope.Ok(http, await svc.RecordSignedAsync(id, body, http.RequestAborted)));
        ctr.MapPost("/contracts/{id:long}/verify-signed", async (long id, ContractActionRequest body, HttpContext http, ContractService svc) =>
            Envelope.Ok(http, await svc.VerifySignedAsync(id, body, http.RequestAborted)));
        ctr.MapPost("/contracts/{id:long}/cancel", async (long id, ContractActionRequest body, HttpContext http, ContractService svc) =>
            Envelope.Ok(http, await svc.CancelAsync(id, body, http.RequestAborted)));
    }
}
