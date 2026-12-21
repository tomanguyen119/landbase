using LandBase.Modules.Agency;
using LandBase.Modules.Agency.Commission;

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
        }).RequiresModuleEnabled("agency");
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
        }).RequiresModuleEnabled("agency");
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
        // ADR-076: configurable commission – policies (versioned, approved), simulator, lines, recalculation, statements.
        var cm = agy.MapGroup("/commission");
        cm.MapGet("/policies", async (string? status, HttpContext http, CommissionPolicyService s) => Envelope.Ok(http, await s.ListAsync(status, http.RequestAborted)));
        cm.MapGet("/policies/{id:long}", async (long id, HttpContext http, CommissionPolicyService s) => Envelope.Ok(http, await s.GetAsync(id, http.RequestAborted)));
        cm.MapPost("/policies", async (CommissionPolicyRequest body, HttpContext http, CommissionPolicyService s) =>
        {
            var r = await s.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/agy/commission/policies/{r.Id}", r);
        }).RequireIdempotencyKey().RequiresModuleEnabled("agency");
        cm.MapPut("/policies/{id:long}", async (long id, CommissionPolicyRequest body, HttpContext http, CommissionPolicyService s) =>
            Envelope.Ok(http, await s.UpdateAsync(id, body, http.RequestAborted)));
        cm.MapPost("/policies/{id:long}/versions", async (long id, HttpContext http, CommissionPolicyService s) =>
        {
            var r = await s.NewVersionAsync(id, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/agy/commission/policies/{r.Id}", r);
        }).RequireIdempotencyKey();
        cm.MapPost("/policies/{id:long}/submit", async (long id, CommissionPolicyActionRequest body, HttpContext http, CommissionPolicyService s) =>
            Envelope.Ok(http, await s.SubmitAsync(id, body, http.RequestAborted)));
        cm.MapPost("/policies/{id:long}/retire", async (long id, CommissionPolicyActionRequest body, HttpContext http, CommissionPolicyService s) =>
            Envelope.Ok(http, await s.RetireAsync(id, body, http.RequestAborted)));
        cm.MapPost("/policies/{id:long}/simulate", async (long id, SimulationRequest body, HttpContext http, CommissionPolicyService s) =>
            Envelope.Ok(http, await s.SimulateAsync(id, body, http.RequestAborted)));
        cm.MapGet("/lines", async (long? partnerId, long? transactionId, string? status, string? lineType, long? statementId, DateOnly? from, DateOnly? to,
                int? page, int? pageSize, HttpContext http, CommissionStatementService s) =>
            Envelope.Ok(http, await s.LinesAsync(partnerId, transactionId, status, lineType, statementId, from, to, page ?? 1, pageSize ?? 100, http.RequestAborted)));
        cm.MapPost("/recalculate", async (RecalcRequest body, HttpContext http, CommissionStatementService s) =>
            Envelope.Ok(http, await s.RecalculateAsync(body, http.RequestAborted)));
        cm.MapGet("/statements", async (long? partnerId, string? status, int? page, int? pageSize, HttpContext http, CommissionStatementService s) =>
            Envelope.Ok(http, await s.ListAsync(partnerId, status, page ?? 1, pageSize ?? 50, http.RequestAborted)));
        cm.MapGet("/statements/{id:long}", async (long id, HttpContext http, CommissionStatementService s) => Envelope.Ok(http, await s.GetAsync(id, http.RequestAborted)));
        cm.MapPost("/statements", async (StatementGenerateRequest body, HttpContext http, CommissionStatementService s) =>
        {
            var r = await s.GenerateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/agy/commission/statements/{r.Id}", r);
        }).RequireIdempotencyKey();
        cm.MapPost("/statements/{id:long}/adjustments", async (long id, StatementAdjustRequest body, HttpContext http, CommissionStatementService s) =>
            Envelope.Ok(http, await s.AdjustAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();
        cm.MapPost("/statements/{id:long}/adjustments/{lineId:long}/remove", async (long id, long lineId, StatementActionRequest body, HttpContext http,
            CommissionStatementService s) => Envelope.Ok(http, await s.RemoveAdjustmentAsync(id, lineId, body, http.RequestAborted)));
        cm.MapPost("/statements/{id:long}/submit", async (long id, StatementActionRequest body, HttpContext http, CommissionStatementService s) =>
            Envelope.Ok(http, await s.SubmitAsync(id, body, http.RequestAborted)));
        cm.MapPost("/statements/{id:long}/cancel", async (long id, StatementActionRequest body, HttpContext http, CommissionStatementService s) =>
            Envelope.Ok(http, await s.CancelAsync(id, body, http.RequestAborted)));
        cm.MapPost("/statements/{id:long}/mark-paid", async (long id, StatementPaidRequest body, HttpContext http, CommissionStatementService s) =>
            Envelope.Ok(http, await s.MarkPaidAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();
        // ADR-080: tax & accounting mechanism – payee tax profile, parameters status, invoice, HROnline export, accounting events, reports.
        agy.MapGet("/partners/{id:long}/tax-profile", async (long id, HttpContext http, PayeeTaxProfileService s) =>
            Envelope.Ok(http, await s.GetAsync(id, http.RequestAborted)));
        agy.MapPut("/partners/{id:long}/tax-profile", async (long id, PayeeTaxProfileRequest body, HttpContext http, PayeeTaxProfileService s) =>
            Envelope.Ok(http, await s.UpdateAsync(id, body, http.RequestAborted)));
        cm.MapGet("/tax-parameters", async (long? legalEntityId, DateOnly? onDate, HttpContext http, CommissionTaxParameters s) =>
            Envelope.Ok(http, await s.StatusAsync(legalEntityId, onDate, http.RequestAborted)));
        cm.MapPost("/statements/{id:long}/invoice", async (long id, StatementInvoiceRequest body, HttpContext http, CommissionStatementService s) =>
            Envelope.Ok(http, await s.RecordInvoiceAsync(id, body, http.RequestAborted)));
        cm.MapGet("/statements/{id:long}/export-hronline", async (long id, HttpContext http, CommissionStatementService s) =>
        {
            var f = await s.ExportHrOnlineAsync(id, http.RequestAborted);
            return Results.File(f.Content, "text/csv; charset=utf-8", f.FileName);
        });
        cm.MapPost("/accounting/sync", async (AccountingSyncRequest body, HttpContext http, CommissionAccountingService s) =>
            Envelope.Ok(http, await s.SyncAsync(body, http.RequestAborted)));
        cm.MapGet("/accounting/events", async (long? legalEntityId, long? statementId, long? transactionId, string? sourceType, DateOnly? from, DateOnly? to,
                HttpContext http, CommissionAccountingService s) =>
            Envelope.Ok(http, await s.ListEventsAsync(legalEntityId, statementId, transactionId, sourceType, from, to, http.RequestAborted)));
        cm.MapGet("/reports/pit", async (long? legalEntityId, DateOnly? from, DateOnly? to, HttpContext http, CommissionAccountingService s) =>
            Envelope.Ok(http, await s.PitRegisterAsync(legalEntityId, from, to, http.RequestAborted)));
        cm.MapGet("/reports/deferred", async (long? legalEntityId, long? projectId, DateOnly? asOf, HttpContext http, CommissionAccountingService s) =>
            Envelope.Ok(http, await s.DeferredAsync(legalEntityId, projectId, asOf, http.RequestAborted)));
        cm.MapGet("/reports/recognised", async (long? legalEntityId, DateOnly? from, DateOnly? to, HttpContext http, CommissionAccountingService s) =>
            Envelope.Ok(http, await s.RecognisedAsync(legalEntityId, from, to, http.RequestAborted)));
        cm.MapGet("/reports/{report}/export", async (string report, long? legalEntityId, DateOnly? from, DateOnly? to, long? projectId, HttpContext http,
            CommissionAccountingService s) =>
        {
            var f = await s.ExportAsync(report, legalEntityId, from, to, projectId, http.RequestAborted);
            return Results.File(f.Content, "text/csv; charset=utf-8", f.FileName);
        });
        agy.MapPost("/allocations/{id:long}/revoke", async (long id, RevokeRequest body, HttpContext http, DistributionService svc) =>
            Envelope.Ok(http, await svc.RevokeAsync(id, body, http.RequestAborted)));
    }
}
