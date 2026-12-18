using LandBase.Modules.Contract.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Modules.Contract;

/// <summary>
/// Custom fields on sale contracts (ADR-079): view = ctr.contract.view in the project's scope; edit = ctr.contract.create in scope. Custom fields
/// are descriptive data next to the contract (e.g. guarantee bank); they never change the approved contract content or its values.
/// </summary>
internal sealed class ContractCustomFieldAccess(ContractService contracts, IPermissionChecker permissions, IProjectAccess access) : ICustomFieldEntityAccess
{
    public string EntityType => CustomFieldEntityTypes.Contract;
    public string Label => "Hợp đồng mua bán";
    public string ViewPermission => ContractPermissions.ContractView;
    public IReadOnlyCollection<string> SupportedScopes { get; } = [CustomFieldScopes.Project];

    public async Task<CustomFieldEntityContext> ResolveAsync(long entityId, bool forEdit, CancellationToken ct = default)
    {
        var c = await contracts.GetAsync(entityId, ct);
        if (forEdit) permissions.Ensure(ContractPermissions.ContractCreate);
        var canEdit = permissions.Has(ContractPermissions.ContractCreate)
                      && (await access.ForPermissionAsync(ContractPermissions.ContractCreate, ct)).Allows(c.ProjectId);
        if (forEdit && !canEdit) throw new NotFoundException("Hợp đồng", entityId);
        // ADR-096 (BQ-172): once signed, fields merged into the contract text (LockAfterSign) are locked; internal-tracking ones stay editable.
        var signed = c.Status is "SIGNED" or "LIQUIDATED" or "TERMINATED";
        return new CustomFieldEntityContext(ContractService.Entity, c.LegalEntityId, c.ProjectId, null, canEdit, signed);
    }
}
