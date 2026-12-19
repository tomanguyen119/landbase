using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Legal.Contracts;
using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Legal;

/// <summary>M05 – registration (01 §3.1).</summary>
public static class LegalModule
{
    public const string Code = "M05";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(LegalPermissions.DocumentView, Code, "Xem hồ sơ pháp lý dự án"),
        new(LegalPermissions.DocumentManage, Code, "Nhập/sửa giấy tờ pháp lý nháp"),
        new(LegalPermissions.DocumentVerify, Code, "Xác minh, thu hồi, thay thế giấy tờ pháp lý (người thứ hai, không phải AI)", PermissionRisk.Sensitive,
            HumanOnly: true),
        new(LegalPermissions.DocumentConfidentialView, Code, "Xem nội dung/tệp giấy tờ pháp lý mật", PermissionRisk.Sensitive),
        new(LegalPermissions.DocTypeManage, Code, "Danh mục loại giấy tờ pháp lý"),
        new(LegalPermissions.SalesGateView, Code, "Xem hồ sơ và trạng thái cổng bán hàng"),
        new(LegalPermissions.SalesGatePrepare, Code, "Chuẩn bị danh mục hồ sơ mở bán", PermissionRisk.Sensitive),
        new(LegalPermissions.SalesGateConfirm, Code, "Xác nhận mục hồ sơ mở bán (người thứ hai, không phải AI)", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
        new(LegalPermissions.SalesGateSubmit, Code, "Trình quyết định mở/thu hẹp/đóng cổng bán hàng", PermissionRisk.Sensitive),
        new(LegalPermissions.SalesGateApprove, Code, "Duyệt quyết định cổng bán hàng – mở bán dự án (không phải AI)", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        registry.AddWorkflowDocumentType(SalesGateWorkflowHandler.Registration);
        // What must be in the dossier before selling (BQ-02/BQ-03): a legal decision of the developer, so there is no default – an unconfigured
        // rule keeps every gate closed.
        registry.AddRuleDefinition(new BusinessRuleDefinition(
            RuleCode: LegalCodes.SalesGateRequirementsRule, Category: "LEGAL", Name: "Danh mục hồ sơ điều kiện mở bán theo cấp cổng",
            Description: "Danh mục giấy tờ phải có (đã xác minh, còn hiệu lực, xác nhận bởi người thứ hai) trước khi mở cổng bán hàng của phân khu: " +
                         "HOLD (giữ chỗ, bắt buộc ít nhất một hồ sơ), DEPOSIT (đặt cọc), CONTRACT (ký hợp đồng). Các cấp cộng dồn. Do pháp chế đề xuất và phê duyệt (02 §4).",
            ValueSchemaJson: SalesGateRules.RequirementsSchemaJson,
            AllowedScopes: "LEGAL_ENTITY,PROJECT", OwnerModule: Code));
    }

    public static IServiceCollection AddLegalModule(this IServiceCollection services)
    {
        services.AddScoped<LegalDocumentService>();
        services.AddScoped<SalesGateService>();
        // ADR-099 AI read tools and screen context
        services.AddScoped<IAiTool, LegalDocumentListTool>();
        services.AddScoped<IAiTool, LegalDeadlineListTool>();
        services.AddScoped<IAiTool, SalesGateOverviewTool>();
        services.AddScoped<IAiContextEntityResolver, LegalDocumentContextResolver>();
        services.AddScoped<IWorkflowDocumentHandler, SalesGateWorkflowHandler>();
        return services;
    }
}
