using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Budget.Contracts;
using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Budget;

/// <summary>M18 – registration (01 §3.1, ADR-032). Permissions as 05 §7 bud.*.</summary>
public static class BudgetModule
{
    public const string Code = "M18";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(BudgetPermissions.BudgetView, Code, "Xem ngân sách dự án và so sánh ngân sách – cam kết"),
        new(BudgetPermissions.BudgetManage, Code, "Lập, trình, hủy phiên bản ngân sách", PermissionRisk.Sensitive),
        new(BudgetPermissions.BudgetApprove, Code, "Duyệt phiên bản ngân sách (không phải người lập)", PermissionRisk.Critical, HumanOnly: true),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        registry.AddWorkflowDocumentType(BudgetWorkflowHandler.Registration);
    }

    public static IServiceCollection AddBudgetModule(this IServiceCollection services)
    {
        services.AddScoped<BudgetService>();
        services.AddScoped<LandBase.Modules.Budget.Contracts.IBudgetLookup, BudgetLookup>();   // ADR-097
        services.AddScoped<IBudgetCostCodes, BudgetCostCodes>();   // ADR-102
        services.AddScoped<IBudgetPosition, BudgetPosition>();   // ADR-117
        services.AddScoped<IAiTool, BudgetComparisonTool>();
        services.AddScoped<IWorkflowDocumentHandler, BudgetWorkflowHandler>();
        return services;
    }
}
