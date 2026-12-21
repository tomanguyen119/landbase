using LandBase.Platform.Rules.BusinessModel;

namespace LandBase.Api;

/// <summary>
/// /api/v1/core/business-model – enterprise business configuration (ADR-112). Reading: core.bizconfig.view (the enabled-module list for the
/// menu: any internal user). Changing: core.bizconfig.manage (critical, step-up), always with a reason and the version the user saw.
/// </summary>
internal static class BusinessModelEndpoints
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/v1/core/business-model");
        g.MapGet("", async (HttpContext http, BusinessModelService s) => Envelope.Ok(http, await s.GetAsync(http.RequestAborted)));
        g.MapGet("/catalogue", (HttpContext http, BusinessModelService s) => Envelope.Ok(http, s.Catalogue()));
        g.MapGet("/modules", async (HttpContext http, BusinessModelService s) => Envelope.Ok(http, await s.EnabledModulesAsync(http.RequestAborted)));
        g.MapGet("/recommendation", async (string? types, HttpContext http, BusinessModelService s) =>
            Envelope.Ok(http, await s.RecommendAsync(types?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), http.RequestAborted)));
        g.MapGet("/history", async (int? page, int? pageSize, HttpContext http, BusinessModelService s) =>
            Envelope.Ok(http, await s.HistoryAsync(page, pageSize, http.RequestAborted)));
        g.MapPut("/profile", async (ProfileRequest body, HttpContext http, BusinessModelService s) =>
            Envelope.Ok(http, await s.SetProfileAsync(body, http.RequestAborted)));
        g.MapPut("/legal-entities/{id:long}/profile", async (long id, LegalEntityProfileRequest body, HttpContext http, BusinessModelService s) =>
            Envelope.Ok(http, await s.SetLegalEntityProfileAsync(id, body, http.RequestAborted)));
        g.MapPut("/modules/{key}", async (string key, ModuleRequest body, HttpContext http, BusinessModelService s) =>
            Envelope.Ok(http, await s.SetModuleAsync(key, body, http.RequestAborted)));
        g.MapPost("/apply-recommendation", async (ApplyRecommendationRequest body, HttpContext http, BusinessModelService s) =>
            Envelope.Ok(http, await s.ApplyRecommendationAsync(body, http.RequestAborted)));
    }
}
