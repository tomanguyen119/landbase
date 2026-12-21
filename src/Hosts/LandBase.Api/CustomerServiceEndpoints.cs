using LandBase.Modules.CustomerService;

namespace LandBase.Api;

/// <summary>/api/v1/cs – customer service tickets for staff (ADR-027). The customer portal side is in PortalEndpoints (ADR-043).</summary>
internal static class CustomerServiceEndpoints
{
    public static void Map(WebApplication app)
    {
        var cs = app.MapGroup("/api/v1/cs");

        cs.MapGet("/tickets", async (string? status, string? category, long? assignedUserId, long? customerId, long? projectId, long? propertyId, bool? overdue,
                string? q, int? page, int? pageSize, HttpContext http, TicketService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new TicketListQuery(status, category, assignedUserId, customerId, projectId, propertyId, overdue, q, page ?? 1,
                pageSize ?? 50), http.RequestAborted)));
        cs.MapGet("/tickets/{id:long}", async (long id, HttpContext http, TicketService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        cs.MapPost("/tickets", async (TicketRequest body, HttpContext http, TicketService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/cs/tickets/{r.Id}", r);
        }).RequiresModuleEnabled("customer-service");
        cs.MapPost("/tickets/{id:long}/assign", async (long id, TicketAssignRequest body, HttpContext http, TicketService svc) =>
            Envelope.Ok(http, await svc.AssignAsync(id, body, http.RequestAborted)));
        foreach (var (path, act) in new (string, Func<TicketService, long, TicketStepRequest, CancellationToken, Task<TicketDto>>)[]
                 {
                     ("start", (s, id, b, ct) => s.StartAsync(id, b, ct)), ("wait-customer", (s, id, b, ct) => s.WaitCustomerAsync(id, b, ct)),
                     ("resolve", (s, id, b, ct) => s.ResolveAsync(id, b, ct)), ("reopen", (s, id, b, ct) => s.ReopenAsync(id, b, ct)),
                     ("cancel", (s, id, b, ct) => s.CancelAsync(id, b, ct)),
                 })
            cs.MapPost($"/tickets/{{id:long}}/{path}", async (long id, TicketStepRequest body, HttpContext http, TicketService svc) =>
                Envelope.Ok(http, await act(svc, id, body, http.RequestAborted)));
        cs.MapPost("/tickets/{id:long}/close", async (long id, TicketCloseRequest body, HttpContext http, TicketService svc) =>
            Envelope.Ok(http, await svc.CloseAsync(id, body, http.RequestAborted)));
        // AI draft of a reply (ADR-072): text only; the person edits it and sends it with /comments. no-store: never kept for idempotent replay.
        cs.MapPost("/tickets/{id:long}/ai-draft-reply", async (long id, HttpContext http, TicketDraftService svc) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Envelope.Ok(http, await svc.DraftReplyAsync(id, http.RequestAborted));
        });
        cs.MapPost("/tickets/{id:long}/comments", async (long id, TicketCommentRequest body, HttpContext http, TicketService svc) =>
            Envelope.Ok(http, await svc.CommentAsync(id, body, http.RequestAborted)));
    }
}
