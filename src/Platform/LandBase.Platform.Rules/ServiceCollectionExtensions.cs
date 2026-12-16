using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Platform.Rules;

public static class RulesServiceCollectionExtensions
{
    public static IServiceCollection AddLandBaseRules(this IServiceCollection services)
    {
        services.AddScoped<IBusinessRules, BusinessRuleService>();
        services.AddScoped<RuleAdministration>();
        services.AddScoped<RuleDefinitionRegistrar>();
        services.AddScoped<RuleQueries>();
        return services;
    }
}
