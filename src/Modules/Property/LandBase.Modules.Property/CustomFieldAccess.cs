using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Modules.Property;

/// <summary>Custom fields on properties (ADR-079): view = prop.property.view in the project's scope; edit = prop.property.manage in scope.</summary>
internal sealed class PropertyCustomFieldAccess(PropertyService properties, IPermissionChecker permissions, IProjectAccess access) : ICustomFieldEntityAccess
{
    public string EntityType => CustomFieldEntityTypes.Property;
    public string Label => "Sản phẩm (căn / lô)";
    public string ViewPermission => PropertyPermissions.View;
    public IReadOnlyCollection<string> SupportedScopes { get; } = [CustomFieldScopes.Project, CustomFieldScopes.PropertyType];

    public async Task<CustomFieldEntityContext> ResolveAsync(long entityId, bool forEdit, CancellationToken ct = default)
    {
        var p = await properties.GetAsync(entityId, ct);
        if (forEdit) permissions.Ensure(PropertyPermissions.Manage);
        var canEdit = permissions.Has(PropertyPermissions.Manage) && (await access.ForPermissionAsync(PropertyPermissions.Manage, ct)).Allows(p.ProjectId);
        if (forEdit && !canEdit) throw new NotFoundException("Sản phẩm", entityId);
        return new CustomFieldEntityContext(PropertyService.EntityName, p.LegalEntityId, p.ProjectId, p.PropertyTypeId, canEdit);
    }
}
