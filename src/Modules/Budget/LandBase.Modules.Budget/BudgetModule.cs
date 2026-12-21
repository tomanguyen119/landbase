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
        // LD-020 / BR-FIN-02: optional; not configured = WARN with 0 % tolerance (commitments are never refused without it).
        registry.AddRuleDefinition(new BusinessRuleDefinition(
            RuleCode: BudgetControlRule.Code, Category: "ACCOUNTING", Name: "Kiểm soát cam kết vượt ngân sách",
            Description: "Khi một đơn mua được phát hành, hợp đồng nhà thầu có hiệu lực hoặc phát sinh được duyệt làm Cam kết của dự án vượt " +
                         "Ngân sách đã duyệt × (1 + tolerancePct %): ALLOW – cho qua; WARN – cho qua và ghi nhật ký; REQUIRE_APPROVAL – người duyệt " +
                         "phải ghi lý do chấp thuận vượt; BLOCK – từ chối. Chưa cấu hình thì như WARN, 0 % (LD-020).",
            ValueSchemaJson: BudgetControlRule.Schema, AllowedScopes: "LEGAL_ENTITY,PROJECT", OwnerModule: Code, BlockingWhenMissing: false));
    }

    public static IServiceCollection AddBudgetModule(this IServiceCollection services)
    {
        services.AddScoped<BudgetService>();
        services.AddScoped<LandBase.Modules.Budget.Contracts.IBudgetLookup, BudgetLookup>();   // ADR-097
        services.AddScoped<IBudgetCostCodes, BudgetCostCodes>();   // ADR-102
        services.AddScoped<IBudgetPosition, BudgetPosition>();   // ADR-117
        services.AddScoped<IBudgetMeasures, BudgetMeasuresReader>();   // LD-020: the one definition of the budget measures
        services.AddScoped<IBudgetControl, BudgetControl>();   // LD-020: FIN_BUDGET_CONTROL
        services.AddScoped<IAiTool, BudgetComparisonTool>();
        services.AddScoped<IWorkflowDocumentHandler, BudgetWorkflowHandler>();
        return services;
    }
}
