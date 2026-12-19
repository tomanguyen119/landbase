using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Land.Contracts;
using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Land;

/// <summary>M03 – registration (01 §3.1, ADR-035). Permissions as 05 §7 land.* / ivm.*.</summary>
public static class LandModule
{
    public const string Code = "M03";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(LandPermissions.ParcelView, Code, "Xem sổ thửa đất"),
        new(LandPermissions.ParcelManage, Code, "Thêm / sửa thông tin thửa đất", PermissionRisk.Sensitive),
        new(LandPermissions.ParcelVerify, Code, "Xác minh pháp lý thửa đất với giấy tờ gốc / đánh dấu tranh chấp (không phải người nhập)", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
        new(LandPermissions.CaseView, Code, "Xem phương án đầu tư", PermissionRisk.Sensitive),
        new(LandPermissions.CaseManage, Code, "Lập, trình, hủy phương án đầu tư", PermissionRisk.Sensitive),
        new(LandPermissions.CaseApprove, Code, "Duyệt phương án đầu tư (không phải người lập)", PermissionRisk.Critical, HumanOnly: true),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        registry.AddWorkflowDocumentType(CaseWorkflowHandler.Registration);
    }

    public static IServiceCollection AddLandModule(this IServiceCollection services)
    {
        services.AddScoped<ParcelService>();
        services.AddScoped<IAiTool, ParcelListTool>();
        services.AddScoped<IAiTool, InvestmentCaseListTool>();
        services.AddScoped<IAiContextEntityResolver, InvestmentCaseContextResolver>();
        services.AddScoped<IAiContextEntityResolver, ParcelContextResolver>();
        services.AddScoped<InvestmentService>();
        services.AddScoped<Analytics.InvestmentAnalyticsService>();   // ADR-102
        services.AddScoped<IAiTool, CaseAnalyticsTool>();
        services.AddScoped<IWorkflowDocumentHandler, CaseWorkflowHandler>();
        return services;
    }
}
