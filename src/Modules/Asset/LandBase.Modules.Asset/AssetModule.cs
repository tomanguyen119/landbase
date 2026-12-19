using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Asset.Contracts;
using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Asset;

/// <summary>M16 – registration (01 §3.1, ADR-033). Permissions as 05 §7 ast.*.</summary>
public static class AssetModule
{
    public const string Code = "M16";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(AssetPermissions.AssetView, Code, "Xem sổ tài sản và nhật ký điều chuyển"),
        new(AssetPermissions.AssetManage, Code, "Đăng ký tài sản, điều chuyển / giao người giữ, đề nghị thanh lý", PermissionRisk.Sensitive),
        new(AssetPermissions.DisposalApprove, Code, "Duyệt thanh lý tài sản (không phải người đề nghị)", PermissionRisk.Critical, HumanOnly: true),
        new(AssetPermissions.DepreciationPrepare, Code, "Khai báo khấu hao tài sản, lập / tính lại kỳ khấu hao", PermissionRisk.Sensitive),
        new(AssetPermissions.DepreciationConfirm, Code, "Xác nhận kỳ khấu hao do người khác lập", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        registry.AddWorkflowDocumentType(DisposalWorkflowHandler.Registration);
    }

    public static IServiceCollection AddAssetModule(this IServiceCollection services)
    {
        services.AddScoped<AssetService>();
        // ADR-099 AI read tool and screen context
        services.AddScoped<IAiTool, AssetListTool>();
        services.AddScoped<IAiContextEntityResolver, AssetContextResolver>();
        services.AddScoped<DepreciationService>();
        services.AddScoped<LandBase.Modules.Accounting.Contracts.IPostingSource, DepreciationPostingSource>();
        services.AddScoped<IWorkflowDocumentHandler, DisposalWorkflowHandler>();
        return services;
    }
}
