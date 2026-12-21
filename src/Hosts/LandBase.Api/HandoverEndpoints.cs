using LandBase.Modules.Handover;

namespace LandBase.Api;

/// <summary>/api/v1/hdo – handover plans and units, inspections and defects (06 §3, ADR-022, ADR-023).</summary>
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
        }).RequiresModuleEnabled("handover");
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

        // ------------------------------------------------------------------ configuration: defect categories, checklist templates
        hdo.MapGet("/defect-categories", async (bool? activeOnly, HttpContext http, ConfigService svc) =>
            Envelope.Ok(http, await svc.CategoriesAsync(activeOnly ?? false, http.RequestAborted)));
        hdo.MapPost("/defect-categories", async (DefectCategoryRequest body, HttpContext http, ConfigService svc) =>
        {
            var r = await svc.CreateCategoryAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/hdo/defect-categories/{r.Id}", r);
        });
        hdo.MapPut("/defect-categories/{id:long}", async (long id, DefectCategoryRequest body, HttpContext http, ConfigService svc) =>
            Envelope.Ok(http, await svc.UpdateCategoryAsync(id, body, http.RequestAborted)));
        hdo.MapGet("/checklist-templates", async (string? status, string? purpose, HttpContext http, ConfigService svc) =>
            Envelope.Ok(http, await svc.TemplatesAsync(status, purpose, http.RequestAborted)));
        hdo.MapGet("/checklist-templates/{id:long}", async (long id, HttpContext http, ConfigService svc) =>
            Envelope.Ok(http, await svc.TemplateAsync(id, http.RequestAborted)));
        hdo.MapPost("/checklist-templates", async (ChecklistTemplateRequest body, HttpContext http, ConfigService svc) =>
        {
            var r = await svc.CreateTemplateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/hdo/checklist-templates/{r.Id}", r);
        });
        hdo.MapPut("/checklist-templates/{id:long}", async (long id, ChecklistTemplateRequest body, HttpContext http, ConfigService svc) =>
            Envelope.Ok(http, await svc.UpdateTemplateAsync(id, body, http.RequestAborted)));
        hdo.MapPost("/checklist-templates/{id:long}/activate", async (long id, ChecklistActionRequest body, HttpContext http, ConfigService svc) =>
            Envelope.Ok(http, await svc.ActivateTemplateAsync(id, body, http.RequestAborted)));
        hdo.MapPost("/checklist-templates/{id:long}/retire", async (long id, ChecklistActionRequest body, HttpContext http, ConfigService svc) =>
            Envelope.Ok(http, await svc.RetireTemplateAsync(id, body, http.RequestAborted)));

        // ------------------------------------------------------------------ inspections
        hdo.MapPost("/items/{id:long}/inspections", async (long id, StartInspectionRequest body, HttpContext http, InspectionService svc) =>
        {
            var r = await svc.StartAsync(id, body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/hdo/inspections/{r.Id}", r);
        });
        hdo.MapGet("/inspections/{id:long}", async (long id, HttpContext http, InspectionService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        hdo.MapPut("/inspections/{id:long}/results", async (long id, InspectionResultsRequest body, HttpContext http, InspectionService svc) =>
            Envelope.Ok(http, await svc.RecordResultsAsync(id, body, http.RequestAborted)));
        hdo.MapPost("/inspections/{id:long}/complete", async (long id, InspectionActionRequest body, HttpContext http, InspectionService svc) =>
            Envelope.Ok(http, await svc.CompleteAsync(id, body, http.RequestAborted)));
        hdo.MapPost("/inspections/{id:long}/cancel", async (long id, InspectionActionRequest body, HttpContext http, InspectionService svc) =>
            Envelope.Ok(http, await svc.CancelAsync(id, body, http.RequestAborted)));

        // ------------------------------------------------------------------ defects (punch list)
        hdo.MapGet("/defects", async (long? itemId, long? propertyId, long? projectId, string? status, bool? openOnly, bool? blocksHandover,
            long? responsibleUserId, bool? overdueOnly, int? page, int? pageSize, HttpContext http, DefectService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new DefectListQuery(itemId, propertyId, projectId, status, openOnly, blocksHandover, responsibleUserId,
                overdueOnly, page ?? 1, pageSize ?? 50), http.RequestAborted)));
        hdo.MapGet("/defects/{id:long}", async (long id, HttpContext http, DefectService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        hdo.MapPost("/defects", async (CreateDefectRequest body, HttpContext http, DefectService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/hdo/defects/{r.Id}", r);
        });
        foreach (var (path, act) in new (string, Func<DefectService, long, DefectActionRequest, CancellationToken, Task<DefectDto>>)[]
                 {
                     ("assign", (s, id, b, ct) => s.AssignAsync(id, b, ct)), ("start", (s, id, b, ct) => s.StartAsync(id, b, ct)),
                     ("fix", (s, id, b, ct) => s.FixAsync(id, b, ct)), ("verify", (s, id, b, ct) => s.VerifyAsync(id, b, ct)),
                     ("close", (s, id, b, ct) => s.CloseAsync(id, b, ct)), ("hold", (s, id, b, ct) => s.HoldAsync(id, b, ct)),
                     ("resume", (s, id, b, ct) => s.ResumeAsync(id, b, ct)), ("cancel", (s, id, b, ct) => s.CancelAsync(id, b, ct)),
                 })
            hdo.MapPost($"/defects/{{id:long}}/{path}", async (long id, DefectActionRequest body, HttpContext http, DefectService svc) =>
                Envelope.Ok(http, await act(svc, id, body, http.RequestAborted)));
    }
}
