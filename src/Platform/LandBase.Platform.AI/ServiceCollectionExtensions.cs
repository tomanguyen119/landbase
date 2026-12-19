using LandBase.Platform.Abstractions;
using LandBase.Platform.AI.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Platform.AI;

public static class AiServiceCollectionExtensions
{
    /// <summary>
    /// AI platform, slice 1 (READ / SUGGEST). <paramref name="secrets"/> comes from the host's secret store (configuration section
    /// "AiSecrets"); provider adapters are registered by the host (e.g. AddLandBaseAnthropic) so this module does not depend on any SDK.
    /// </summary>
    public static IServiceCollection AddLandBaseAi(this IServiceCollection services, IReadOnlyDictionary<string, string> secrets)
    {
        services.AddSingleton(new AiSecrets(secrets));
        services.AddScoped<AiStore>();
        services.AddScoped<AiGateway>();
        services.AddScoped<AiAdministration>();
        services.AddScoped<ChatService>();
        services.AddScoped<AiEvaluation>(); // ADR-100: evaluation runs (storage + admin view)
        services.AddScoped<IAiDrafter, AiDraftService>();
        services.AddScoped<AiToolRegistry>();
        services.AddScoped<AiToolExecutor>();
        services.AddScoped<AgentRouter>();
        services.AddScoped<AgentRegistry>();
        services.AddScoped<AgentPromptAdministration>();
        services.AddScoped<IWorkflowDocumentHandler, DataPolicyWorkflowHandler>();

        services.AddScoped<IAiTool, MyPendingApprovalsTool>();
        services.AddScoped<IAiTool, RuleOverviewTool>();
        services.AddScoped<IAiTool, SearchDocumentsTool>();
        services.AddScoped<IAiTool, MyNotificationsTool>();
        services.AddScoped<IAiTool, CurrentEntityTool>();
        services.AddScoped<IAiContextEntityResolver, DocumentContextResolver>();
        services.AddScoped<IAiContextEntityResolver, WorkflowInstanceContextResolver>();
        return services;
    }
}
