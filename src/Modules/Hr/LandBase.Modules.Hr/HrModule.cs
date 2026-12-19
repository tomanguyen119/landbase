using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Hr.Contracts;
using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LandBase.Modules.Hr;

/// <summary>M02 HR slice 1 – organisation only (ADR-074). Permissions hr.org.*; provides the reporting lines used by workflow approver types
/// DEPARTMENT_HEAD / DIRECT_MANAGER.</summary>
public static class HrModule
{
    public const string Code = "M02";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(HrPermissions.OrgView, Code, "Xem sơ đồ tổ chức: phòng ban, chức danh, hồ sơ nhân viên"),
        new(HrPermissions.OrgManage, Code, "Quản lý phòng ban (trưởng phòng), chức danh, hồ sơ nhân viên (phòng ban, chức danh, quản lý trực tiếp) – xác định người duyệt theo tổ chức",
            PermissionRisk.Sensitive),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
    }

    public static IServiceCollection AddHrModule(this IServiceCollection services)
    {
        services.AddScoped<OrgService>();
        // ADR-099 AI read tool (no personal data)
        services.AddScoped<IAiTool, OrgStructureTool>();
        // Replaces the platform's empty default whichever is registered first.
        services.Replace(ServiceDescriptor.Scoped<IOrgReportingLines, OrgReportingLines>());
        services.Replace(ServiceDescriptor.Scoped<IDepartmentDirectory, DepartmentDirectory>());   // ADR-096 targeted dashboard sharing
        return services;
    }
}
