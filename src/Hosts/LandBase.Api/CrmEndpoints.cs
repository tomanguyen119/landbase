using LandBase.Platform.Abstractions;
using LandBase.Modules.Crm;

namespace LandBase.Api;

/// <summary>/api/v1/crm – customers, consents, leads, activities, duplicates (06 §3.9, slice 1).</summary>
internal static class CrmEndpoints
{
    public sealed record CompleteBody(string? OutcomeCode);

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/v1/crm");

        g.MapGet("/customers", async (string? search, string? phone, string? idNumber, string? customerType, string? status, int? page, int? pageSize,
                string? tags, string? tagMatch, HttpContext http, CustomerService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new CustomerListQuery(search, phone, idNumber, customerType, status, page ?? 1, pageSize ?? 50,
                CustomFieldFilterParser.Parse(http.Request.Query.Select(kv => new KeyValuePair<string, string?>(kv.Key, kv.Value.ToString()))),
                tags?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), tagMatch),
                http.RequestAborted)));
        g.MapGet("/customers/{id:long}", async (long id, HttpContext http, CustomerService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapPost("/customers", async (CreateCustomerRequest body, HttpContext http, CustomerService svc) =>
        {
            var c = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/crm/customers/{c.Id}", c);
        }).RequiresModuleEnabled("crm");
        g.MapPut("/customers/{id:long}", async (long id, UpdateCustomerRequest body, HttpContext http, CustomerService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));
        // Customer tags (ADR-088): codes of the tenant catalogue CRM_CUSTOMER_TAG; crm.customer.update.
        g.MapPost("/customers/{id:long}/tags", async (long id, CustomerTagRequest body, HttpContext http, CustomerService svc) =>
            Envelope.Ok(http, await svc.AddTagAsync(id, body, http.RequestAborted)));
        g.MapDelete("/customers/{id:long}/tags/{tagCode}", async (long id, string tagCode, HttpContext http, CustomerService svc) =>
            Envelope.Ok(http, await svc.RemoveTagAsync(id, tagCode, http.RequestAborted)));
        g.MapPost("/customers/{id:long}/identities", async (long id, IdentityInput body, HttpContext http, CustomerService svc) =>
            Envelope.Ok(http, await svc.AddIdentityAsync(id, body, http.RequestAborted)));
        g.MapPost("/customers/{id:long}/contact-points", async (long id, AddContactRequest body, HttpContext http, CustomerService svc) =>
            Envelope.Ok(http, await svc.AddContactPointAsync(id, body, http.RequestAborted)));
        g.MapDelete("/customers/{id:long}/contact-points/{cid:long}", async (long id, long cid, HttpContext http, CustomerService svc) =>
            Envelope.Ok(http, await svc.DeactivateContactPointAsync(id, cid, http.RequestAborted)));
        // Full values: never cached by the browser or a proxy (06 §1.9).
        g.MapPost("/customers/{id:long}/pii/reveal", async (long id, RevealRequest body, HttpContext http, CustomerService svc) =>
        {
            var result = await svc.RevealAsync(id, body, http.TraceIdentifier, http.RequestAborted);
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.Pragma = "no-cache";
            return Envelope.Ok(http, result);
        });
        // ADR-096: suggested automation consent purposes (switched off) for the DPO's CRM_CONSENT_PURPOSES value.
        g.MapGet("/consent-purposes/template", (HttpContext http, CustomerService svc) => Envelope.Ok(http, svc.ConsentPurposeTemplate()));
        g.MapGet("/customers/{id:long}/consents", async (long id, HttpContext http, CustomerService svc) =>
            Envelope.Ok(http, await svc.ListConsentsAsync(id, http.RequestAborted)));
        g.MapGet("/customers/{id:long}/consent-purposes", async (long id, HttpContext http, CustomerService svc) =>
            Envelope.Ok(http, await svc.ConsentPurposeOptionsAsync(id, http.RequestAborted)));
        g.MapPost("/customers/{id:long}/consents", async (long id, ConsentInput body, HttpContext http, CustomerService svc) =>
        {
            var c = await svc.GrantConsentAsync(id, body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/crm/customers/{id}/consents", c);
        });
        g.MapPost("/consents/{id:long}/withdraw", async (long id, WithdrawConsentRequest body, HttpContext http, CustomerService svc) =>
            Envelope.Ok(http, await svc.WithdrawConsentAsync(id, body, http.RequestAborted)));

        g.MapGet("/duplicates", async (string? entityType, string? status, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.ListDuplicatesAsync(entityType, status, http.RequestAborted)));
        g.MapPost("/duplicates/{id:long}/dismiss", async (long id, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.DismissDuplicateAsync(id, http.RequestAborted)));
        g.MapPost("/duplicates/{id:long}/merge", async (long id, MergeCustomersRequest body, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.MergeCustomersAsync(id, body, http.RequestAborted)));

        g.MapGet("/leads", async (long? projectId, string? status, string? sourceChannel, long? assignedUserId, string? search, string? phone, int? page,
                int? pageSize, long? campaignId, DateOnly? createdFrom, DateOnly? createdTo, bool? overdue, string? sort, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new LeadListQuery(projectId, status, sourceChannel, assignedUserId, search, phone, page ?? 1,
                pageSize ?? 50, campaignId, CustomFieldFilterParser.Parse(http.Request.Query.Select(kv => new KeyValuePair<string, string?>(kv.Key, kv.Value.ToString()))),
                createdFrom, createdTo, overdue, sort), http.RequestAborted)));
        // Lead workspace report (2026-12): counts only, same scope as the list.
        g.MapGet("/leads/summary", async (long? projectId, string? sourceChannel, long? assignedUserId, long? campaignId, DateOnly? from, DateOnly? to,
                string? bucket, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.SummaryAsync(new LeadSummaryQuery(projectId, sourceChannel, assignedUserId, campaignId, from, to, bucket), http.RequestAborted)));
        g.MapGet("/leads/{id:long}", async (long id, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapPost("/leads", async (LeadRequest body, HttpContext http, LeadService svc) =>
        {
            var (lead, created) = await svc.CreateAsync(body, http.RequestAborted);
            return created ? Envelope.Created(http, $"/api/v1/crm/leads/{lead.Id}", lead) : Envelope.Ok(http, lead);
        }).RequiresModuleEnabled("crm");
        g.MapPut("/leads/{id:long}", async (long id, LeadUpdateRequest body, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));
        g.MapPost("/leads/{id:long}/assign", async (long id, LeadAssignRequest body, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.AssignAsync(id, body, http.RequestAborted)));
        g.MapPost("/leads/{id:long}/status", async (long id, LeadStatusRequest body, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.ChangeStatusAsync(id, body, http.RequestAborted)));
        // ADR-088: close as lost with a catalogue reason; reopen a lost lead (crm.lead.reopen).
        g.MapPost("/leads/{id:long}/close-lost", async (long id, LeadCloseLostRequest body, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.CloseLostAsync(id, body, http.RequestAborted)));
        g.MapPost("/leads/{id:long}/reopen", async (long id, LeadReopenRequest body, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.ReopenAsync(id, body, http.RequestAborted)));
        g.MapPost("/leads/{id:long}/mark-duplicate", async (long id, LeadDuplicateRequest body, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.MarkDuplicateAsync(id, body, http.RequestAborted)));
        g.MapPost("/leads/{id:long}/convert", async (long id, LeadConvertRequest body, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.ConvertAsync(id, body, http.RequestAborted)));

        g.MapGet("/opportunities", async (long? customerId, long? projectId, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.ListOpportunitiesAsync(customerId, projectId, http.RequestAborted)));
        g.MapPost("/opportunities/{id:long}/close-won", async (long id, OpportunityCloseRequest body, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.CloseWonAsync(id, body, http.RequestAborted)));
        g.MapPost("/opportunities/{id:long}/close-lost", async (long id, OpportunityCloseRequest body, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.CloseLostAsync(id, body, http.RequestAborted)));
        g.MapPost("/opportunities/{id:long}/reopen", async (long id, OpportunityReopenRequest body, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.ReopenOpportunityAsync(id, body, http.RequestAborted)));
        // ADR-116: opportunity as the working object of a sale – create for a known customer, move pre-deal stages, shortlist of products.
        g.MapPost("/opportunities", async (OpportunityCreateRequest body, HttpContext http, OpportunityService svc) =>
        {
            var o = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/crm/opportunities/{o.Id}", o);
        }).RequiresModuleEnabled("crm");
        g.MapGet("/opportunities/{id:long}", async (long id, HttpContext http, OpportunityService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapPost("/opportunities/{id:long}/stage", async (long id, OpportunityStageRequest body, HttpContext http, OpportunityService svc) =>
            Envelope.Ok(http, await svc.ChangeStageAsync(id, body, http.RequestAborted)));
        g.MapGet("/opportunities/{id:long}/interests", async (long id, HttpContext http, OpportunityService svc) =>
            Envelope.Ok(http, await svc.ListInterestsAsync(id, http.RequestAborted)));
        g.MapPost("/opportunities/{id:long}/interests", async (long id, OpportunityInterestRequest body, HttpContext http, OpportunityService svc) =>
            Envelope.Ok(http, await svc.AddInterestAsync(id, body, http.RequestAborted)));
        g.MapDelete("/opportunities/{id:long}/interests/{interestId:long}", async (long id, long interestId, HttpContext http, OpportunityService svc) =>
            Envelope.Ok(http, await svc.RemoveInterestAsync(id, interestId, http.RequestAborted)));
        // ADR-116: who owns a customer (sales person / agency / protection) – crm.customer.reassign, reason required, audited.
        g.MapPost("/customers/{id:long}/owner", async (long id, CustomerOwnerRequest body, HttpContext http, OpportunityService svc) =>
            Envelope.Ok(http, await svc.SetOwnerAsync(id, body, http.RequestAborted)));
        g.MapGet("/activities", async (long? leadId, long? customerId, long? opportunityId, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.ListActivitiesAsync(leadId, customerId, http.RequestAborted, opportunityId)));
        g.MapPost("/activities", async (ActivityRequest body, HttpContext http, LeadService svc) =>
        {
            var a = await svc.CreateActivityAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/crm/activities/{a.Id}", a);
        });
        g.MapPost("/activities/{id:long}/done", async (long id, CompleteBody body, HttpContext http, LeadService svc) =>
            Envelope.Ok(http, await svc.CompleteActivityAsync(id, body.OutcomeCode, http.RequestAborted)));
    }
}
