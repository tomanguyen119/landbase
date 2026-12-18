using LandBase.Modules.Agency.Contracts;
using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Agency;

/// <summary>M10 – registration (01 §3.1, ADR-024). Permissions as 05 §7 agy.*; the agency portal stays off until a later slice (05 §6.2).</summary>
public static class AgencyModule
{
    public const string Code = "M10";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(AgencyPermissions.PartnerView, Code, "Xem đối tác đại lý"),
        new(AgencyPermissions.PartnerManage, Code, "Đăng ký đối tác đại lý, cập nhật thông tin liên hệ", PermissionRisk.Sensitive),
        new(AgencyPermissions.PartnerActivate, Code, "Kích hoạt / tạm ngưng / chấm dứt đối tác đại lý (không phải người đăng ký)", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
        new(AgencyPermissions.ContractView, Code, "Xem hợp đồng phân phối và phân giỏ"),
        new(AgencyPermissions.ContractManage, Code, "Lập, trình, hủy hợp đồng phân phối; ghi điều khoản hoa hồng theo hợp đồng đã ký", PermissionRisk.Sensitive),
        new(AgencyPermissions.ContractApprove, Code, "Duyệt (workflow), tạm ngưng, tiếp tục, chấm dứt hợp đồng phân phối", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
        new(AgencyPermissions.AllocationManage, Code, "Phân giỏ căn / phân khu cho hợp đồng phân phối, thu hồi phân giỏ", PermissionRisk.Sensitive),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        registry.AddWorkflowDocumentType(ContractWorkflowHandler.Registration);
    }

    public static IServiceCollection AddAgencyModule(this IServiceCollection services)
    {
        services.AddScoped<PartnerService>();
        services.AddScoped<DistributionService>();
        services.AddScoped<AgencyPortal>();
        services.AddScoped<IAgencyDirectory, AgencyDirectory>();
        services.AddScoped<IWorkflowDocumentHandler, ContractWorkflowHandler>();
        return services;
    }
}
