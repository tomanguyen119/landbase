using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LandBase.Platform.Rules;

public static class RulesServiceCollectionExtensions
{
    public static IServiceCollection AddLandBaseRules(this IServiceCollection services)
    {
        services.AddScoped<IBusinessRules, BusinessRuleService>();
        services.AddScoped<RuleAdministration>();
        services.AddScoped<BusinessRuleWorkflow>();
        services.AddScoped<IWorkflowDocumentHandler>(sp => sp.GetRequiredService<BusinessRuleWorkflow>());
        services.AddScoped<RuleDefinitionRegistrar>();
        services.AddScoped<RuleQueries>();
        // Business Rule Engine (LD-060, ADR-123): extension points are registered on the module registry.
        services.TryAddSingleton<IExtensionPointRegistry>(sp =>
            sp.GetRequiredService<IModuleRegistry>() as IExtensionPointRegistry
            ?? throw new InvalidOperationException("The module registry does not register extension points."));
        services.AddScoped<Engine.RuleEngine>();
        services.AddScoped<IRuleEngine>(sp => sp.GetRequiredService<Engine.RuleEngine>());
        services.AddScoped<Engine.RuleEngineAdministration>();
        // Custom fields (ADR-079): modules register their ICustomFieldEntityAccess adapters.
        services.AddScoped<CustomFields.CustomFieldAdministration>();
        services.AddScoped<CustomFields.CustomFieldValueService>();
        services.AddScoped<ICustomFieldQuery, CustomFields.CustomFieldQuery>();
        services.AddScoped<ICustomFieldMergeReader, CustomFields.CustomFieldMergeReader>();   // ADR-085 document generation
        // Tenant catalogues (ADR-082).
        services.AddScoped<CatalogueService>();
        services.AddScoped<ICatalogue>(sp => sp.GetRequiredService<CatalogueService>());
        services.AddScoped<CatalogueTypeRegistrar>();
        // Vietnamese administrative units (ADR-093): national reference data, read by modules through IAdministrativeUnits.
        services.TryAddSingleton(new DeploymentOptions());   // ADR-094: the host binds section "Deployment"
        services.AddScoped<AdminUnits.AdminUnitService>();
        services.AddScoped<IAdministrativeUnits>(sp => sp.GetRequiredService<AdminUnits.AdminUnitService>());
        // National legal limits with effective dates (ADR-095).
        services.AddScoped<ILegalLimits, LegalLimitService>();
        // Per-tenant feature settings (ADR-096).
        services.AddScoped<ITenantSettings, TenantSettingStore>();
        // Enterprise business configuration (ADR-112).
        services.AddScoped<BusinessModel.BusinessModelService>();
        services.AddScoped<IModuleAvailability, BusinessModel.ModuleAvailability>();   // LD-031: block new documents of a module turned off
        return services;
    }
}
