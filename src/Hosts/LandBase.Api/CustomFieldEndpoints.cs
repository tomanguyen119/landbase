using LandBase.Platform.Abstractions;
using LandBase.Platform.Rules.CustomFields;

namespace LandBase.Api;

/// <summary>
/// /api/v1/core/custom-fields – custom field definitions (core.customfield.manage) and values of one record (ADR-079). Values are read and
/// written with the owning entity's own view / edit permissions, checked by the module's adapter; existing entity responses are unchanged.
/// </summary>
internal static class CustomFieldEndpoints
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/v1/core/custom-fields");
        g.MapGet("/entity-types", (HttpContext http, CustomFieldAdministration admin, IPermissionChecker permissions) =>
        {
            permissions.Ensure(PlatformPermissions.CustomFieldManage);
            return Envelope.Ok(http, new { entityTypes = admin.EntityTypes(), presets = CustomFieldRules.Presets.Keys.Order().ToList(),
                dataTypes = CustomFieldTypes.All });
        });
        g.MapGet("/definitions", async (string entityType, bool? includeInactive, HttpContext http, CustomFieldAdministration admin) =>
            Envelope.Ok(http, await admin.ListAsync(entityType, includeInactive ?? false, http.RequestAborted)));
        g.MapGet("/definitions/{id:long}", async (long id, HttpContext http, CustomFieldAdministration admin) =>
            Envelope.Ok(http, await admin.GetAsync(id, http.RequestAborted)));
        g.MapPost("/definitions", async (CustomFieldDefinitionRequest body, HttpContext http, CustomFieldAdministration admin) =>
        {
            var d = await admin.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/custom-fields/definitions/{d.Id}", d);
        });
        g.MapPut("/definitions/{id:long}", async (long id, CustomFieldDefinitionRequest body, HttpContext http, CustomFieldAdministration admin) =>
            Envelope.Ok(http, await admin.UpdateAsync(id, body, http.RequestAborted)));
        g.MapPost("/definitions/reorder", async (CustomFieldReorderRequest body, HttpContext http, CustomFieldAdministration admin) =>
            Envelope.Ok(http, await admin.ReorderAsync(body, http.RequestAborted)));
        g.MapGet("/values/{entityType}/{entityId:long}", async (string entityType, long entityId, HttpContext http, CustomFieldValueService values) =>
            Envelope.Ok(http, await values.GetAsync(entityType, entityId, http.RequestAborted)));
        g.MapPut("/values/{entityType}/{entityId:long}", async (string entityType, long entityId, SaveCustomFieldValuesRequest body, HttpContext http,
            CustomFieldValueService values) => Envelope.Ok(http, await values.SaveAsync(entityType, entityId, body, http.RequestAborted)));
    }
}
