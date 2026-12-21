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
        services.AddScoped<IFormulaDirectory, FormulaDirectory>();   // ADR-092
        services.AddScoped<FormulaQueries>();
        services.AddScoped<FormulaAdministration>();
        services.AddScoped<FormulaSimulator>();
        services.AddScoped<IFormulaConditionEvaluator, FormulaConditionEvaluator>();   // LD-060 rule engine conditions
        // ADR-099: read tools for the assistant (list, explain a stored result)
        services.AddScoped<LandBase.Platform.AI.Abstractions.IAiTool, FormulaListTool>();
        services.AddScoped<LandBase.Platform.AI.Abstractions.IAiTool, FormulaSnapshotExplainTool>();
        return services;
    }
}
