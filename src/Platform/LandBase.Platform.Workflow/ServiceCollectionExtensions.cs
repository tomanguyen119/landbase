using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LandBase.Platform.Workflow;

public static class WorkflowServiceCollectionExtensions
{
    public static IServiceCollection AddLandBaseWorkflow(this IServiceCollection services)
    {
        // DEPARTMENT_HEAD / DIRECT_MANAGER resolve to nobody until a module (M02 HR) registers its organisation chart.
        services.TryAddScoped<IOrgReportingLines, NoOrgReportingLines>();
        services.AddLandBaseWorkflowWithdrawal();
        services.AddScoped<WorkflowEngine>();
        services.AddScoped<IWorkflowEngine>(sp => sp.GetRequiredService<WorkflowEngine>());
        services.AddScoped<WorkflowAdministration>();
        services.AddScoped<WorkflowQueries>();
        return services;
    }

    /// <summary>Withdrawal of pending approvals alone (both hosts; the Worker has no full engine).</summary>
    public static IServiceCollection AddLandBaseWorkflowWithdrawal(this IServiceCollection services)
    {
        services.TryAddScoped<IWorkflowWithdrawal, WorkflowWithdrawal>();
        return services;
    }

    /// <summary>Worker only: SLA reminder / escalation job, every 15 minutes.</summary>
    public static IServiceCollection AddLandBaseWorkflowJobs(this IServiceCollection services) =>
        services.AddScheduledJob<WorkflowSlaJob>("workflow-sla", "*/15 * * * *", "Nhắc hạn và báo chậm phê duyệt (không tự chuyển người duyệt)");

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
