using LandBase.Modules.Crm.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Modules.Crm;

/// <summary>
/// Custom fields on customers (ADR-079): view = crm.customer.view and the customer linked to a legal entity of the working context; edit =
/// crm.customer.update (merged / anonymised customers are read-only). Identity numbers, bank accounts and the like stay in the encrypted
/// CRM fields – the platform refuses such field definitions.
/// </summary>
internal sealed class CustomerCustomFieldAccess(CustomerService customers, IPermissionChecker permissions) : ICustomFieldEntityAccess
{
    public string EntityType => CustomFieldEntityTypes.Customer;
    public string Label => "Khách hàng";
    public string ViewPermission => CrmPermissions.CustomerView;
    public IReadOnlyCollection<string> SupportedScopes { get; } = [];

    public async Task<CustomFieldEntityContext> ResolveAsync(long entityId, bool forEdit, CancellationToken ct = default)
    {
        var c = await customers.GetAsync(entityId, ct);
        if (forEdit) permissions.Ensure(CrmPermissions.CustomerUpdate);
        var canEdit = permissions.Has(CrmPermissions.CustomerUpdate) && c.Status is not ("MERGED" or "ANONYMIZED");
        if (forEdit && !canEdit) throw new BusinessRuleException("INVALID_TRANSITION", "Khách hàng đã gộp/ẩn danh không sửa được.");
        return new CustomFieldEntityContext(CustomerService.Entity, null, null, null, canEdit);
    }
}

/// <summary>Custom fields on leads (ADR-079): view = crm.lead.view in the lead's project scope; edit = crm.lead.update in scope.</summary>
internal sealed class LeadCustomFieldAccess(LeadService leads, IPermissionChecker permissions, IProjectAccess access) : ICustomFieldEntityAccess
{
    public string EntityType => CustomFieldEntityTypes.Lead;
    public string Label => "Khách tiềm năng (lead)";
    public string ViewPermission => CrmPermissions.LeadView;
    public IReadOnlyCollection<string> SupportedScopes { get; } = [CustomFieldScopes.Project];

    public async Task<CustomFieldEntityContext> ResolveAsync(long entityId, bool forEdit, CancellationToken ct = default)
    {
        var l = await leads.GetAsync(entityId, ct);
        if (forEdit) permissions.Ensure(CrmPermissions.LeadUpdate);
        var canEdit = permissions.Has(CrmPermissions.LeadUpdate)
                      && (l.ProjectId is not { } pid || (await access.ForPermissionAsync(CrmPermissions.LeadUpdate, ct)).Allows(pid));
        if (forEdit && !canEdit) throw new NotFoundException("Lead", entityId);
        return new CustomFieldEntityContext(LeadService.Entity, l.LegalEntityId, l.ProjectId, null, canEdit);
    }
}
