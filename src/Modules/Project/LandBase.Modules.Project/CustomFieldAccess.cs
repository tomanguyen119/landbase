using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Modules.Project;

/// <summary>Custom fields on projects (ADR-079): view = prj.project.view in scope; edit = prj.project.update in scope.</summary>
internal sealed class ProjectCustomFieldAccess(ProjectService projects, IPermissionChecker permissions, IProjectAccess access) : ICustomFieldEntityAccess
{
    public string EntityType => CustomFieldEntityTypes.Project;
    public string Label => "Dự án";
    public string ViewPermission => ProjectPermissions.View;
    public IReadOnlyCollection<string> SupportedScopes { get; } = [CustomFieldScopes.Project];

    public async Task<CustomFieldEntityContext> ResolveAsync(long entityId, bool forEdit, CancellationToken ct = default)
    {
        var p = await projects.GetAsync(entityId, ct);
        if (forEdit) permissions.Ensure(ProjectPermissions.Update);
        var canEdit = permissions.Has(ProjectPermissions.Update) && (await access.ForPermissionAsync(ProjectPermissions.Update, ct)).Allows(p.Id);
        if (forEdit && !canEdit) throw new NotFoundException("Dự án", entityId);
        return new CustomFieldEntityContext(ProjectService.EntityName, p.LegalEntityId, p.Id, null, canEdit);
    }
}
