using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Crm.Contracts;
using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Crm;

/// <summary>M08 – registration (01 §3.1). Permissions as 05 §7.4; lead actions named as in 06 §3.9 (ADR-016).</summary>
public static class CrmModule
{
    public const string Code = "M08";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(CrmPermissions.CustomerView, Code, "Xem hồ sơ khách hàng (bản che)"),
        new(CrmPermissions.CustomerCreate, Code, "Tạo khách hàng"),
        new(CrmPermissions.CustomerUpdate, Code, "Sửa khách hàng, thêm giấy tờ / kênh liên hệ"),
        new(CrmPermissions.ContactView, Code, "Xem SĐT / email / Zalo đầy đủ (reveal, ghi audit)", PermissionRisk.Sensitive),
        new(CrmPermissions.PiiView, Code, "Xem số giấy tờ, ngày sinh, địa chỉ đầy đủ (reveal, step-up, ghi audit)", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
        new(CrmPermissions.ConsentView, Code, "Xem đồng ý xử lý dữ liệu cá nhân"),
        new(CrmPermissions.ConsentManage, Code, "Ghi nhận / rút đồng ý xử lý dữ liệu cá nhân", PermissionRisk.Sensitive),
        new(CrmPermissions.LeadView, Code, "Xem lead"),
        new(CrmPermissions.LeadCreate, Code, "Tạo lead"),
        new(CrmPermissions.LeadUpdate, Code, "Sửa lead, chuyển trạng thái, đánh dấu trùng"),
        new(CrmPermissions.LeadAssign, Code, "Phân công lead"),
        new(CrmPermissions.LeadConvert, Code, "Chuyển lead thành khách hàng + cơ hội"),
        new(CrmPermissions.DuplicateResolve, Code, "Xem / xử lý cặp nghi trùng", PermissionRisk.Sensitive),
        new(CrmPermissions.CustomerMerge, Code, "Gộp khách trùng (chỉ hồ sơ chưa có giao dịch / giấy tờ; không chuyển dữ liệu)", PermissionRisk.Sensitive,
            HumanOnly: true),
        new(CrmPermissions.OpportunityView, Code, "Xem cơ hội"),
        new(CrmPermissions.OpportunityManage, Code, "Tạo / sửa cơ hội"),
        new(CrmPermissions.ActivityView, Code, "Xem hoạt động chăm sóc"),
        new(CrmPermissions.ActivityManage, Code, "Ghi hoạt động chăm sóc"),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        registry.AddRuleDefinition(new BusinessRuleDefinition(
            RuleCode: CrmRules.ConsentPurposes, Category: "CRM", Name: "Mục đích xử lý dữ liệu cá nhân và đồng ý bắt buộc",
            Description: "Danh sách mục đích xử lý dữ liệu cá nhân, phiên bản chính sách bảo vệ dữ liệu hiện hành và thao tác nào bắt buộc có đồng ý " +
                         "(CUSTOMER_CREATE, LEAD_CONVERT). Do pháp chế/DPO phê duyệt (BQ-31); chưa cấu hình thì không tạo khách hàng.",
            ValueSchemaJson: ConsentPolicy.ValueSchema, AllowedScopes: "LEGAL_ENTITY", OwnerModule: Code));
        registry.AddRuleDefinition(new BusinessRuleDefinition(
            RuleCode: CrmRules.LeadAssignment, Category: "CRM", Name: "SLA liên hệ lần đầu của lead",
            Description: "Số phút tối đa từ khi nhận lead đến lần liên hệ đầu tiên. Chưa cấu hình thì lead không có hạn SLA (không chặn).",
            ValueSchemaJson: """{"type":"object","required":["firstContactSlaMinutes"],"properties":{"firstContactSlaMinutes":{"type":"integer","minimum":1,"maximum":10080}}}""",
            AllowedScopes: "LEGAL_ENTITY,PROJECT", OwnerModule: Code, BlockingWhenMissing: false));
    }

    public static IServiceCollection AddCrmModule(this IServiceCollection services)
    {
        services.AddScoped<IMessageAutomationRunner, BirthdayAutomation>();
        services.AddScoped<CustomerService>();
        services.AddScoped<LeadService>();
        services.AddScoped<ICustomFieldEntityAccess, CustomerCustomFieldAccess>();
        services.AddScoped<ICustomFieldEntityAccess, LeadCustomFieldAccess>();
        services.AddScoped<IAiTool, LeadListTool>();
        services.AddScoped<ICustomerDirectory, CustomerDirectory>();
        services.AddScoped<ILeadStatistics, LeadStatistics>();
        // ADR-081: lead triggers, consent-checked customer messages and follow-up tasks for tenant-configured automation rules.
        services.AddScoped<IAutomationTriggerSource, CrmAutomationTriggers>();
        services.AddScoped<IAutomationCustomerChannel, AutomationCustomerChannel>();
        services.AddScoped<IAutomationTaskWriter, AutomationTaskWriter>();
        return services;
    }
}
