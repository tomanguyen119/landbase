using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Reporting.Contracts;
using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Reporting;

/// <summary>M01 – registration (ADR-025): the executive dashboard over the rpt views (07).</summary>
public static class ReportingModule
{
    public const string Code = "M01";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(ReportingPermissions.DashboardView, Code, "Xem bảng điều hành (mỗi chỉ tiêu cần thêm quyền xem nguồn dữ liệu của nó)"),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
    }

    public static IServiceCollection AddReportingModule(this IServiceCollection services)
    {
        services.AddScoped<DashboardService>();
        services.AddScoped<CashFlowService>();
        services.AddScoped<IAiTool, DashboardKpisTool>();
        return services;
    }
}
