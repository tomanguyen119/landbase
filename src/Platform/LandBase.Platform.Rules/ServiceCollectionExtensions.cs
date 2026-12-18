using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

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
        // Tenant catalogues (ADR-082).
        services.AddScoped<CatalogueService>();
        services.AddScoped<ICatalogue>(sp => sp.GetRequiredService<CatalogueService>());
        services.AddScoped<CatalogueTypeRegistrar>();
        return services;
    }
}
