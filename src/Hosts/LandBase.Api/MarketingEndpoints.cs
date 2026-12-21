using LandBase.Modules.Marketing;

namespace LandBase.Api;

/// <summary>/api/v1/mkt – marketing campaigns and their recorded costs (ADR-026).</summary>
internal static class MarketingEndpoints
{
    public static void Map(WebApplication app)
    {
        var mkt = app.MapGroup("/api/v1/mkt");

        mkt.MapGet("/campaigns", async (long? projectId, string? status, string? channel, string? q, int? page, int? pageSize, HttpContext http, CampaignService svc) =>
            Envelope.Ok(http, await svc.ListAsync(projectId, status, channel, q, page ?? 1, pageSize ?? 50, http.RequestAborted)));
        mkt.MapGet("/campaigns/{id:long}", async (long id, HttpContext http, CampaignService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        mkt.MapPost("/campaigns", async (CampaignRequest body, HttpContext http, CampaignService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/mkt/campaigns/{r.Id}", r);
        }).RequiresModuleEnabled("marketing");
        mkt.MapPut("/campaigns/{id:long}", async (long id, CampaignRequest body, HttpContext http, CampaignService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));
        foreach (var (path, act) in new (string, Func<CampaignService, long, CampaignActionRequest, CancellationToken, Task<CampaignDto>>)[]
                 {
                     ("activate", (s, id, b, ct) => s.ActivateAsync(id, b, ct)), ("pause", (s, id, b, ct) => s.PauseAsync(id, b, ct)),
                     ("resume", (s, id, b, ct) => s.ResumeAsync(id, b, ct)), ("end", (s, id, b, ct) => s.EndAsync(id, b, ct)),
                     ("cancel", (s, id, b, ct) => s.CancelAsync(id, b, ct)),
                 })
            mkt.MapPost($"/campaigns/{{id:long}}/{path}", async (long id, CampaignActionRequest body, HttpContext http, CampaignService svc) =>
                Envelope.Ok(http, await act(svc, id, body, http.RequestAborted)));
        mkt.MapPost("/campaigns/{id:long}/costs", async (long id, CostRequest body, HttpContext http, CampaignService svc) =>
            Envelope.Ok(http, await svc.AddCostAsync(id, body, http.RequestAborted)));
        mkt.MapPost("/costs/{id:long}/void", async (long id, VoidCostRequest body, HttpContext http, CampaignService svc) =>
            Envelope.Ok(http, await svc.VoidCostAsync(id, body, http.RequestAborted)));
    }
}
