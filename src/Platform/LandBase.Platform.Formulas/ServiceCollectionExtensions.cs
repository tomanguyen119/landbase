using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Platform.Formulas;

public static class FormulaServiceCollectionExtensions
{
    /// <summary>Dynamic formula engine (ADR-091). Modules add their <see cref="IFormulaFieldSource"/> (whitelisted system fields) themselves.</summary>
    public static IServiceCollection AddLandBaseFormulas(this IServiceCollection services)
    {
        services.AddScoped<FormulaStore>();
        services.AddScoped<IFormulaEngine, FormulaEngine>();
        services.AddScoped<FormulaQueries>();
        services.AddScoped<FormulaAdministration>();
        services.AddScoped<FormulaSimulator>();
        services.AddScoped<FormulaWorkflow>();
        services.AddScoped<IWorkflowDocumentHandler>(sp => sp.GetRequiredService<FormulaWorkflow>());
        return services;
    }
}
