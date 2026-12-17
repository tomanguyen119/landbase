using LandBase.Modules.Handover;

namespace LandBase.Api;

/// <summary>/api/v1/hdo – handover plans and units, slice 1 (06 §3.21, ADR-022).</summary>
internal static class HandoverEndpoints
{
    public static void Map(WebApplication app)
    {
        var hdo = app.MapGroup("/api/v1/hdo");

        hdo.MapGet("/requirements", (HttpContext http) => Envelope.Ok(http, HandoverService.Requirements()));

        hdo.MapGet("/plans", async (long? projectId, string? status, int? page, int? pageSize, HttpContext http, PlanService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new PlanListQuery(projectId, status, page ?? 1, pageSize ?? 50), http.RequestAborted)));
        hdo.MapGet("/plans/{id:long}", async (long id, HttpContext http, PlanService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        hdo.MapPost("/plans", async (PlanRequest body, HttpContext http, PlanService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/hdo/plans/{r.Id}", r);
        });
        hdo.MapPost("/plans/{id:long}/submit", async (long id, PlanActionRequest body, HttpContext http, PlanService svc) =>
            Envelope.Ok(http, await svc.SubmitAsync(id, body, http.RequestAborted)));
        hdo.MapPost("/plans/{id:long}/cancel", async (long id, PlanActionRequest body, HttpContext http, PlanService svc) =>
            Envelope.Ok(http, await svc.CancelAsync(id, body, http.RequestAborted)));
        hdo.MapPost("/plans/{id:long}/items", async (long id, AddItemRequest body, HttpContext http, HandoverService svc) =>
        {
            var r = await svc.AddItemAsync(id, body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/hdo/items/{r.Id}", r);
        });

        hdo.MapGet("/items", async (long? planId, long? projectId, string? status, long? transactionId, int? page, int? pageSize, HttpContext http,
            HandoverService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new ItemListQuery(planId, projectId, status, transactionId, page ?? 1, pageSize ?? 50), http.RequestAborted)));
        hdo.MapGet("/items/{id:long}", async (long id, HttpContext http, HandoverService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        hdo.MapPost("/items/{id:long}/eligibility-checks", async (long id, PrepareCheckRequest body, HttpContext http, HandoverService svc) =>
            Envelope.Ok(http, await svc.PrepareCheckAsync(id, body, http.RequestAborted)));
        hdo.MapPost("/eligibility-checks/{id:long}/confirm", async (long id, HttpContext http, HandoverService svc) =>
            Envelope.Ok(http, await svc.ConfirmCheckAsync(id, http.RequestAborted)));
        hdo.MapPost("/items/{id:long}/invite", async (long id, ItemActionRequest body, HttpContext http, HandoverService svc) =>
            Envelope.Ok(http, await svc.InviteAsync(id, body, http.RequestAborted)));
        hdo.MapPost("/items/{id:long}/schedule", async (long id, ScheduleRequest body, HttpContext http, HandoverService svc) =>
            Envelope.Ok(http, await svc.ScheduleAsync(id, body, http.RequestAborted)));
        hdo.MapPost("/items/{id:long}/notify", async (long id, NoticeRequest body, HttpContext http, HandoverService svc) =>
            Envelope.Ok(http, await svc.NotifyAsync(id, body, http.RequestAborted)));
        hdo.MapPost("/items/{id:long}/start-inspection", async (long id, ItemActionRequest body, HttpContext http, HandoverService svc) =>
            Envelope.Ok(http, await svc.StartInspectionAsync(id, body, http.RequestAborted)));
        hdo.MapPost("/items/{id:long}/finish-inspection", async (long id, InspectionRequest body, HttpContext http, HandoverService svc) =>
            Envelope.Ok(http, await svc.FinishInspectionAsync(id, body, http.RequestAborted)));
        hdo.MapPost("/items/{id:long}/refuse", async (long id, ItemActionRequest body, HttpContext http, HandoverService svc) =>
            Envelope.Ok(http, await svc.RefuseAsync(id, body, http.RequestAborted)));
        hdo.MapPost("/items/{id:long}/postpone", async (long id, ItemActionRequest body, HttpContext http, HandoverService svc) =>
            Envelope.Ok(http, await svc.PostponeAsync(id, body, http.RequestAborted)));
        hdo.MapPost("/items/{id:long}/cancel-appointment", async (long id, ItemActionRequest body, HttpContext http, HandoverService svc) =>
            Envelope.Ok(http, await svc.CancelAppointmentAsync(id, body, http.RequestAborted)));
        hdo.MapPost("/items/{id:long}/recheck", async (long id, ItemActionRequest body, HttpContext http, HandoverService svc) =>
            Envelope.Ok(http, await svc.RecheckAsync(id, body, http.RequestAborted)));
        hdo.MapPost("/items/{id:long}/minutes", async (long id, MinutesRequest body, HttpContext http, HandoverService svc) =>
            Envelope.Ok(http, await svc.RecordMinutesAsync(id, body, http.RequestAborted)));
        hdo.MapPost("/minutes/{id:long}/void", async (long id, VoidMinutesRequest body, HttpContext http, HandoverService svc) =>
            Envelope.Ok(http, await svc.VoidMinutesAsync(id, body, http.RequestAborted)));
        hdo.MapPost("/items/{id:long}/complete", async (long id, ItemActionRequest body, HttpContext http, HandoverService svc) =>
            Envelope.Ok(http, await svc.CompleteAsync(id, body, http.RequestAborted)));
    }
}
