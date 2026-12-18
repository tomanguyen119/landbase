using LandBase.Platform.Abstractions;
using LandBase.Platform.Rules;

namespace LandBase.Api;

/// <summary>/api/v1/core/catalogues – tenant business lists (ADR-082). Reading items: any internal user (dropdowns); changing: core.catalogue.manage.</summary>
internal static class CatalogueEndpoints
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/v1/core/catalogues");
        g.MapGet("/types", async (HttpContext http, CatalogueService svc) => Envelope.Ok(http, await svc.TypesAsync(http.RequestAborted)));
        g.MapGet("/{typeCode}/items", async (string typeCode, bool? includeInactive, HttpContext http, CatalogueService svc) =>
            Envelope.Ok(http, await svc.ItemsAsync(typeCode, includeInactive ?? false, http.RequestAborted)));
        g.MapPost("/{typeCode}/items", async (string typeCode, CatalogueItemRequest body, HttpContext http, CatalogueService svc) =>
        {
            var item = await svc.CreateAsync(typeCode, body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/catalogues/items/{item.Id}", item);
        });
        g.MapPut("/items/{id:long}", async (long id, CatalogueItemUpdate body, HttpContext http, CatalogueService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));
        g.MapPost("/items/{id:long}/deactivate", async (long id, HttpContext http, CatalogueService svc) =>
            Envelope.Ok(http, await svc.SetActiveAsync(id, false, http.RequestAborted)));
        g.MapPost("/items/{id:long}/activate", async (long id, HttpContext http, CatalogueService svc) =>
            Envelope.Ok(http, await svc.SetActiveAsync(id, true, http.RequestAborted)));
        g.MapDelete("/items/{id:long}", async (long id, HttpContext http, CatalogueService svc) =>
        {
            await svc.DeleteAsync(id, http.RequestAborted);
            return Envelope.Ok(http, new { id, deleted = true });
        });
    }
}
