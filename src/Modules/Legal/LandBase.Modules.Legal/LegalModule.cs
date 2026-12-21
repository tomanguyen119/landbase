using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Legal.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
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
        new(LegalPermissions.RiskView, Code, "Xem bảng rủi ro pháp lý (giấy tờ sắp/đã hết hạn, cổng mở vượt hồ sơ)"),
        // ADR-122 (LD-014): legal hold on a unit / transaction – drafted by legal, placed and lifted only with a second person's approval.
        new(LegalPermissions.HoldManage, Code, "Lập, trình, đề nghị gỡ lệnh phong tỏa pháp lý căn / giao dịch", PermissionRisk.Sensitive),
        new(LegalPermissions.HoldApprove, Code, "Duyệt lập / gỡ lệnh phong tỏa pháp lý (người thứ hai, không phải AI)", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        registry.AddWorkflowDocumentType(SalesGateWorkflowHandler.Registration);
        registry.AddWorkflowDocumentType(LegalHoldWorkflowHandler.Registration);
        // What must be in the dossier before selling (BQ-02/BQ-03): a legal decision of the developer, so there is no default – an unconfigured
        // rule keeps every gate closed.
        registry.AddRuleDefinition(new BusinessRuleDefinition(
            RuleCode: LegalCodes.SalesGateRequirementsRule, Category: "LEGAL", Name: "Danh mục hồ sơ điều kiện mở bán theo cấp cổng",
            Description: "Danh mục giấy tờ phải có (đã xác minh, còn hiệu lực, xác nhận bởi người thứ hai) trước khi mở cổng bán hàng của phân khu: " +
                         "HOLD (giữ chỗ, bắt buộc ít nhất một hồ sơ), DEPOSIT (đặt cọc), CONTRACT (ký hợp đồng). Các cấp cộng dồn. Do pháp chế đề xuất và phê duyệt (02 §4).",
            ValueSchemaJson: SalesGateRules.RequirementsSchemaJson,
            AllowedScopes: "LEGAL_ENTITY,PROJECT", OwnerModule: Code));
        // ADR-115: when to warn before a legal document expires – an operational setting (not a legal rule); 30 days when missing.
        registry.AddRuleDefinition(new BusinessRuleDefinition(
            RuleCode: LegalCodes.ExpiryAlertRule, Category: "LEGAL", Name: "Mốc nhắc hạn giấy tờ pháp lý",
            Description: "Số ngày trước ngày hết hạn để nhắc (ví dụ [90,30,7]); mỗi mốc chỉ nhắc một lần, và nhắc khi đã hết hạn. Không cấu hình: nhắc trước 30 ngày. onLapse: RESTRICT (mặc định – hồ sơ mất hiệu lực hạ ngay mức được bán hiệu lực) hoặc WARN (chỉ cảnh báo); không bao giờ tự đóng cổng đã duyệt.",
            ValueSchemaJson: """{"type":"object","additionalProperties":false,"required":["daysBefore"],"properties":{"daysBefore":{"type":"array","minItems":1,"maxItems":10,"items":{"type":"integer","minimum":0,"maximum":365}},"onLapse":{"enum":["RESTRICT","WARN"]}}}""",
            AllowedScopes: "LEGAL_ENTITY", OwnerModule: Code, BlockingWhenMissing: false));
    }

    public static IServiceCollection AddLegalModule(this IServiceCollection services)
    {
        services.AddScoped<LegalDocumentService>();
        services.AddScoped<SalesGateService>();
        services.AddScoped<SalesGateEligibilityService>();
        services.AddScoped<ISalesGateEligibility>(sp => sp.GetRequiredService<SalesGateEligibilityService>());
        services.AddScoped<LegalRiskService>();
        // ADR-099 AI read tools and screen context
        services.AddScoped<IAiTool, LegalDocumentListTool>();
        services.AddScoped<IAiTool, LegalDeadlineListTool>();
        services.AddScoped<IAiTool, SalesGateOverviewTool>();
        services.AddScoped<IAiContextEntityResolver, LegalDocumentContextResolver>();
        services.AddScoped<IWorkflowDocumentHandler, SalesGateWorkflowHandler>();
        // ADR-122: legal hold (LD-014) and its read-only check for the other modules
        services.AddScoped<LegalHoldService>();
        services.AddScoped<ILegalHoldQuery, LegalHoldQuery>();
        services.AddScoped<IWorkflowDocumentHandler, LegalHoldWorkflowHandler>();
        return services;
    }

    /// <summary>Worker only (ADR-115): daily legal document expiry alerts. Needs IProjectDirectory, IBusinessRules, INotificationSink.</summary>
    public static IServiceCollection AddLegalJobs(this IServiceCollection services)
    {
        services.AddScoped<LegalExpiryAlerter>();
        services.AddScheduledJob<LegalExpiryAlertJob>(LegalExpiryAlertJob.JobId, "15 0 * * *",
            "Nhắc hạn giấy tờ pháp lý (mốc D90/D30/D7…, đã hết hạn) và đánh dấu giấy tờ hết hiệu lực; không đóng/mở cổng bán hàng");
        return services;
    }
}
