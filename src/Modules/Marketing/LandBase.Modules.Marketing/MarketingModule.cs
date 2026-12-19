using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Marketing.Contracts;
using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Marketing;

/// <summary>M07 – registration (01 §3.1, ADR-026). Permissions as 05 §7 mkt.*.</summary>
public static class MarketingModule
{
    public const string Code = "M07";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(MarketingPermissions.CampaignView, Code, "Xem chiến dịch marketing, chi phí và số lead theo chiến dịch"),
        new(MarketingPermissions.CampaignManage, Code, "Lập, chạy, tạm dừng, kết thúc, hủy chiến dịch marketing", PermissionRisk.Sensitive),
        new(MarketingPermissions.CostManage, Code, "Ghi nhận / hủy chi phí chiến dịch theo hóa đơn, xác nhận nhà cung cấp (số quản trị)", PermissionRisk.Sensitive),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
    }

    public static IServiceCollection AddMarketingModule(this IServiceCollection services)
    {
        services.AddScoped<CampaignService>();
        // ADR-099 AI read tool and screen context
        services.AddScoped<IAiTool, CampaignPerformanceTool>();
        services.AddScoped<IAiContextEntityResolver, CampaignContextResolver>();
        services.AddScoped<IMarketingDirectory, MarketingDirectory>();
        return services;
    }
}
