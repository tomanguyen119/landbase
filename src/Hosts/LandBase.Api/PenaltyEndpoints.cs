using LandBase.Modules.Collection;

namespace LandBase.Api;

/// <summary>/api/v1/col/penalties – late-payment penalty policies, "try it" calculation and notices (ADR-082). Nothing here charges, posts or changes
/// a receivable balance.</summary>
internal static class PenaltyEndpoints
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/v1/col/penalties");
        g.MapGet("/policies", async (long? projectId, string? status, HttpContext http, PenaltyPolicyService svc) =>
            Envelope.Ok(http, await svc.ListAsync(projectId, status, http.RequestAborted)));
        g.MapGet("/policies/{id:long}", async (long id, HttpContext http, PenaltyPolicyService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapPost("/policies", async (PenaltyPolicyRequest body, HttpContext http, PenaltyPolicyService svc) =>
        {
            var p = await svc.CreateDraftAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/col/penalties/policies/{p.Id}", p);
        });
        g.MapPost("/policies/{id:long}/submit", async (long id, HttpContext http, PenaltyPolicyService svc) =>
            Envelope.Ok(http, await svc.SubmitAsync(id, http.RequestAborted)));
        g.MapPost("/policies/{id:long}/retire", async (long id, HttpContext http, PenaltyPolicyService svc) =>
            Envelope.Ok(http, await svc.RetireAsync(id, http.RequestAborted)));

        g.MapGet("/limits", async (long? projectId, HttpContext http, PenaltyPolicyService svc) =>   // ADR-095 legal limits + business settings
            Envelope.Ok(http, await svc.LimitsAsync(projectId, http.RequestAborted)));
        g.MapGet("/preview", async (long transactionId, DateOnly? asOf, long? policyId, HttpContext http, PenaltyNoticeService svc) =>
            Envelope.Ok(http, await svc.PreviewAsync(transactionId, asOf, policyId, http.RequestAborted)));

        g.MapGet("/notices", async (long? projectId, long? transactionId, string? status, HttpContext http, PenaltyNoticeService svc) =>
            Envelope.Ok(http, await svc.ListAsync(projectId, transactionId, status, http.RequestAborted)));
        g.MapGet("/notices/{id:long}", async (long id, HttpContext http, PenaltyNoticeService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapPost("/notices/run", async (PenaltyNoticeRunRequest body, HttpContext http, PenaltyNoticeService svc) =>
            Envelope.Ok(http, await svc.RunAsync(body, http.RequestAborted))).RequireIdempotencyKey();
        g.MapPost("/notices/{id:long}/approve", async (long id, HttpContext http, PenaltyNoticeService svc) =>
            Envelope.Ok(http, await svc.ApproveAsync(id, http.RequestAborted)));
        g.MapPost("/notices/{id:long}/issue", async (long id, HttpContext http, PenaltyNoticeService svc) =>
            Envelope.Ok(http, await svc.IssueAsync(id, http.RequestAborted)));
        g.MapPost("/notices/{id:long}/cancel", async (long id, PenaltyNoticeReason body, HttpContext http, PenaltyNoticeService svc) =>
            Envelope.Ok(http, await svc.CancelAsync(id, body, http.RequestAborted)));
        g.MapPost("/notices/{id:long}/waive-request", async (long id, PenaltyNoticeReason body, HttpContext http, PenaltyNoticeService svc) =>
            Envelope.Ok(http, await svc.RequestWaiverAsync(id, body, http.RequestAborted)));
        g.MapPost("/notices/{id:long}/waive-approve", async (long id, HttpContext http, PenaltyNoticeService svc) =>
            Envelope.Ok(http, await svc.DecideWaiverAsync(id, true, new PenaltyNoticeReason(null), http.RequestAborted)));
        g.MapPost("/notices/{id:long}/waive-reject", async (long id, PenaltyNoticeReason body, HttpContext http, PenaltyNoticeService svc) =>
            Envelope.Ok(http, await svc.DecideWaiverAsync(id, false, body, http.RequestAborted)));
    }
}
