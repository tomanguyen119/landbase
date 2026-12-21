using LandBase.Modules.Legal;

namespace LandBase.Api;

/// <summary>/api/v1/lgl – legal document types, legal documents, sales gate checklist and decisions (06 §3.6).</summary>
internal static class LegalEndpoints
{
    public sealed record CancelBody(string? Reason);

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/v1/lgl");
        g.MapGet("/document-types", async (HttpContext http, LegalDocumentService svc) => Envelope.Ok(http, await svc.ListTypesAsync()));
        g.MapPost("/document-types", async (DocTypeRequest body, HttpContext http, LegalDocumentService svc) =>
        {
            var t = await svc.SaveTypeAsync(null, body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/lgl/document-types/{t.Id}", t);
        });
        g.MapPut("/document-types/{id:long}", async (long id, DocTypeRequest body, HttpContext http, LegalDocumentService svc) =>
            Envelope.Ok(http, await svc.SaveTypeAsync(id, body, http.RequestAborted)));

        g.MapGet("/legal-documents", async (long? projectId, long? subdivisionId, string? status, long? typeId, int? expiringWithinDays, string? search,
                int? page, int? pageSize, HttpContext http, LegalDocumentService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new LegalDocumentListQuery(projectId, subdivisionId, status, typeId, expiringWithinDays, search, page ?? 1,
                pageSize ?? 50), http.RequestAborted)));
        g.MapGet("/legal-documents/{id:long}", async (long id, HttpContext http, LegalDocumentService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapPost("/legal-documents", async (LegalDocumentRequest body, HttpContext http, LegalDocumentService svc) =>
        {
            var d = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/lgl/legal-documents/{d.Id}", d);
        }).RequiresModuleEnabled("legal");
        g.MapPut("/legal-documents/{id:long}", async (long id, LegalDocumentRequest body, HttpContext http, LegalDocumentService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body with { RowVersion = body.RowVersion ?? ProjectEndpoints.IfMatch(http) }, http.RequestAborted)));
        g.MapDelete("/legal-documents/{id:long}", async (long id, string? rowVersion, HttpContext http, LegalDocumentService svc) =>
        {
            await svc.DeleteDraftAsync(id, rowVersion ?? ProjectEndpoints.IfMatch(http), http.RequestAborted);
            return Envelope.Ok(http, new { id, deleted = true });
        });
        g.MapPost("/legal-documents/{id:long}/verify", async (long id, LegalDocumentActionRequest body, HttpContext http, LegalDocumentService svc) =>
            Envelope.Ok(http, await svc.VerifyAsync(id, body, http.RequestAborted)));
        g.MapPost("/legal-documents/{id:long}/revoke", async (long id, LegalDocumentActionRequest body, HttpContext http, LegalDocumentService svc) =>
            Envelope.Ok(http, await svc.RevokeAsync(id, body, http.RequestAborted)));
        g.MapPost("/legal-documents/{id:long}/supersede", async (long id, LegalDocumentActionRequest body, HttpContext http, LegalDocumentService svc) =>
            Envelope.Ok(http, await svc.SupersedeAsync(id, body, http.RequestAborted)));

        g.MapGet("/subdivisions/{sid:long}/sales-gate", async (long sid, HttpContext http, SalesGateService svc) =>
            Envelope.Ok(http, await svc.GetAsync(sid, http.RequestAborted)));
        g.MapPost("/subdivisions/{sid:long}/sales-gate/sync", async (long sid, HttpContext http, SalesGateService svc) =>
            Envelope.Ok(http, await svc.SyncAsync(sid, http.RequestAborted)));
        g.MapPost("/sales-gate-checks/{id:long}/prepare", async (long id, CheckPrepareRequest body, HttpContext http, SalesGateService svc) =>
            Envelope.Ok(http, await svc.PrepareAsync(id, body, http.RequestAborted)));
        g.MapPost("/sales-gate-checks/{id:long}/confirm", async (long id, CheckConfirmRequest body, HttpContext http, SalesGateService svc) =>
            Envelope.Ok(http, await svc.ConfirmAsync(id, body, http.RequestAborted)));
        g.MapGet("/sales-gate-decisions", async (long? projectId, string? status, HttpContext http, SalesGateService svc) =>
            Envelope.Ok(http, await svc.ListDecisionsAsync(projectId, status, http.RequestAborted)));
        g.MapPost("/sales-gate-decisions", async (GateDecisionRequest body, HttpContext http, SalesGateService svc) =>
        {
            var d = await svc.SubmitDecisionAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/lgl/sales-gate-decisions/{d.Id}", d);
        });
        g.MapPost("/sales-gate-decisions/{id:long}/cancel", async (long id, CancelBody body, HttpContext http, SalesGateService svc) =>
            Envelope.Ok(http, await svc.CancelDecisionAsync(id, body.Reason, http.RequestAborted)));

        // ADR-115: effective sales eligibility (stored gate capped by today's dossier) and the legal risk dashboard.
        g.MapGet("/subdivisions/{sid:long}/sales-eligibility", async (long sid, HttpContext http, SalesGateService svc) =>
            Envelope.Ok(http, await svc.EligibilityAsync(sid, http.RequestAborted)));
        g.MapGet("/risk-dashboard", async (long? projectId, int? withinDays, HttpContext http, LegalRiskService svc) =>
            Envelope.Ok(http, await svc.GetAsync(projectId, withinDays, http.RequestAborted)));

        // ADR-122 (LD-014): legal hold on a unit / transaction – placed and lifted four-eyes through workflow LGL_HOLD (/api/v1/wf/tasks/{id}/act).
        g.MapGet("/legal-holds", async (long? projectId, long? propertyId, long? transactionId, string? status, HttpContext http, LegalHoldService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new LegalHoldListQuery(projectId, propertyId, transactionId, status), http.RequestAborted)));
        g.MapGet("/legal-holds/{id:long}", async (long id, HttpContext http, LegalHoldService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapPost("/legal-holds", async (LegalHoldRequest body, HttpContext http, LegalHoldService svc) =>
        {
            var h = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/lgl/legal-holds/{h.Id}", h);
        });
        g.MapPut("/legal-holds/{id:long}", async (long id, LegalHoldRequest body, HttpContext http, LegalHoldService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body with { RowVersion = body.RowVersion ?? ProjectEndpoints.IfMatch(http) }, http.RequestAborted)));
        g.MapDelete("/legal-holds/{id:long}", async (long id, string? rowVersion, HttpContext http, LegalHoldService svc) =>
        {
            await svc.DeleteDraftAsync(id, rowVersion ?? ProjectEndpoints.IfMatch(http), http.RequestAborted);
            return Envelope.Ok(http, new { id, deleted = true });
        });
        g.MapPost("/legal-holds/{id:long}/submit", async (long id, LegalHoldActionRequest body, HttpContext http, LegalHoldService svc) =>
            Envelope.Ok(http, await svc.SubmitAsync(id, body, http.RequestAborted)));
        g.MapPost("/legal-holds/{id:long}/withdraw", async (long id, LegalHoldActionRequest body, HttpContext http, LegalHoldService svc) =>
            Envelope.Ok(http, await svc.WithdrawAsync(id, body, http.RequestAborted)));
        g.MapPost("/legal-holds/{id:long}/lift", async (long id, LegalHoldActionRequest body, HttpContext http, LegalHoldService svc) =>
            Envelope.Ok(http, await svc.RequestLiftAsync(id, body, http.RequestAborted)));
        g.MapPost("/legal-holds/{id:long}/lift/withdraw", async (long id, LegalHoldActionRequest body, HttpContext http, LegalHoldService svc) =>
            Envelope.Ok(http, await svc.WithdrawLiftAsync(id, body, http.RequestAborted)));
    }
}
