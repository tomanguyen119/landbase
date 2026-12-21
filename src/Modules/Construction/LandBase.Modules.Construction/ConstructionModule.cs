using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Construction.Contracts;
using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Construction;

/// <summary>M14 – registration (01 §3.1, ADR-034). Permissions as 05 §7 ops.*.</summary>
public static class ConstructionModule
{
    public const string Code = "M14";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(ConstructionPermissions.MilestoneView, Code, "Xem mốc tiến độ thi công"),
        new(ConstructionPermissions.MilestoneManage, Code, "Lập / sửa / hủy mốc tiến độ kế hoạch", PermissionRisk.Sensitive),
        new(ConstructionPermissions.MilestoneReport, Code, "Báo cáo mốc đã đạt kèm biên bản nghiệm thu", PermissionRisk.Sensitive),
        new(ConstructionPermissions.MilestoneConfirm, Code, "Xác nhận mốc tiến độ (người thứ hai; làm đến hạn các đợt thu theo tiến độ)", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
    }

    public static IServiceCollection AddConstructionModule(this IServiceCollection services)
    {
        services.AddScoped<MilestoneService>();
        services.AddScoped<MilestoneStatusMapService>();   // LD-026 milestone → unit construction status mapping
        services.AddScoped<MilestoneUnitStatusApplier>();
        services.AddScoped<IMilestoneDirectory, MilestoneDirectory>();   // ADR-089 due terms of MILESTONE installments
        services.AddScoped<IAiTool, MilestoneListTool>();
        return services;
    }
}
