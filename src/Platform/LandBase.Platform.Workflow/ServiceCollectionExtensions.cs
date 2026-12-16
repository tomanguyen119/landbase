using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Platform.Workflow;

public static class WorkflowServiceCollectionExtensions
{
    public static IServiceCollection AddLandBaseWorkflow(this IServiceCollection services)
    {
        services.AddScoped<WorkflowEngine>();
        services.AddScoped<IWorkflowEngine>(sp => sp.GetRequiredService<WorkflowEngine>());
        services.AddScoped<WorkflowAdministration>();
        services.AddScoped<WorkflowQueries>();
        return services;
    }

    /// <summary>Start-up check: every registered document type has exactly one handler (otherwise approvals could end without effect).</summary>
    public static void EnsureWorkflowHandlers(IModuleRegistry registry, IEnumerable<IWorkflowDocumentHandler> handlers)
    {
        var byType = handlers.GroupBy(h => h.DocumentType).ToDictionary(g => g.Key, g => g.Count());
        foreach (var t in registry.WorkflowDocumentTypes)
            if (byType.GetValueOrDefault(t.Code) != 1)
                throw new InvalidOperationException($"Workflow document type {t.Code} needs exactly one IWorkflowDocumentHandler.");
        foreach (var code in byType.Keys.Where(c => registry.WorkflowDocumentTypes.All(t => t.Code != c)))
            throw new InvalidOperationException($"Workflow handler for unregistered document type {code}.");
    }
}
