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
        new(CrmPermissions.LeadReopen, Code, "Mở lại lead đã mất (ghi audit)"),
        new(CrmPermissions.DuplicateResolve, Code, "Xem / xử lý cặp nghi trùng", PermissionRisk.Sensitive),
        new(CrmPermissions.CustomerMerge, Code, "Gộp khách trùng (chỉ hồ sơ chưa có giao dịch / giấy tờ; không chuyển dữ liệu)", PermissionRisk.Sensitive,
            HumanOnly: true),
        new(CrmPermissions.OpportunityView, Code, "Xem cơ hội"),
        new(CrmPermissions.OpportunityManage, Code, "Tạo / sửa cơ hội, đóng thắng / thua"),
        new(CrmPermissions.OpportunityReopen, Code, "Mở lại cơ hội đã đóng (ghi audit)"),
        new(CrmPermissions.CustomerReassign, Code, "Đổi người / đại lý phụ trách khách hàng, thời hạn bảo vệ khách (ghi lý do, audit)", PermissionRisk.Sensitive),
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
        // LD-006: customer protection. No approved row = scope NONE (nothing is protected – the behaviour before LD-006).
        registry.AddRuleDefinition(new BusinessRuleDefinition(
            RuleCode: CrmRules.ProtectionPolicy, Category: "CRM", Name: "Bảo vệ khách hàng",
            Description: "Phạm vi bảo vệ khách (NONE – không bảo vệ, SALE – bảo vệ cho người bán đăng ký / được giao, AGENCY – bảo vệ cho đại lý đưa khách vào), " +
                         "số ngày bảo vệ (1–365) và có gia hạn khi người được bảo vệ ghi hoạt động chăm sóc hay không. Trong thời hạn, người khác không giữ chỗ " +
                         "cho khách đó; chuyển giao qua đổi người phụ trách (crm.customer.reassign). Chưa cấu hình = NONE.",
            ValueSchemaJson: ProtectionPolicy.ValueSchema, AllowedScopes: "LEGAL_ENTITY,PROJECT", OwnerModule: Code, BlockingWhenMissing: false));
        // LD-007 (b): opportunity WON when the sale contract of its deal is signed. No approved row = enabled.
        registry.AddRuleDefinition(new BusinessRuleDefinition(
            RuleCode: CrmRules.OpportunityAutoWon, Category: "CRM", Name: "Cơ hội tự thắng khi hợp đồng được ký",
            Description: "Khi hợp đồng mua bán của giao dịch được ký và xác nhận, cơ hội gắn với giao dịch chuyển WON (lý do CONTRACT_SIGNED). " +
                         "Giữ chỗ / đặt cọc không bao giờ làm cơ hội thắng. Chưa cấu hình = bật; đặt enabled = false để tắt.",
            ValueSchemaJson: """{"type":"object","required":["enabled"],"properties":{"enabled":{"type":"boolean"}}}""",
            AllowedScopes: "LEGAL_ENTITY,PROJECT", OwnerModule: Code, BlockingWhenMissing: false));
        foreach (var c in Catalogues()) registry.AddCatalogueType(c);
    }

    /// <summary>Tenant-editable lists (ADR-082): none of these codes drives a status machine; seeds are the values the system shipped with.</summary>
    public static IEnumerable<CatalogueTypeDefinition> Catalogues()
    {
        static IReadOnlyList<CatalogueSeedItem> Seeds(params (string Code, string Label)[] items) =>
            items.Select((x, i) => new CatalogueSeedItem(x.Code, x.Label, (i + 1) * 10)).ToList();
        yield return new(CrmCatalogues.LeadSource, Code, "Nguồn khách tiềm năng / kênh marketing",
            "Nguồn của lead và kênh của chiến dịch marketing (dùng chung để lead nhận kênh của chiến dịch). Chỉ dùng để thống kê.",
            AllowCustomItems: true, AllowChildren: false, AllowColor: true, Seeds(("WEBSITE", "Website"), ("FACEBOOK", "Facebook"), ("ZALO", "Zalo"),
                ("GOOGLE", "Google"), ("TIKTOK", "TikTok"), ("EVENT", "Sự kiện"), ("REFERRAL", "Giới thiệu"), ("AGENCY", "Đại lý"),
                ("WALK_IN", "Khách đến trực tiếp"), ("HOTLINE", "Tổng đài"), ("IMPORT", "Nhập file"), ("OTHER", "Khác")));
        yield return new(CrmCatalogues.ActivityType, Code, "Loại hoạt động chăm sóc",
            "Loại hoạt động ghi cho lead / khách hàng. Hoạt động hoàn thành đầu tiên của lead mới là lần liên hệ đầu, bất kể loại.",
            AllowCustomItems: true, AllowChildren: false, AllowColor: true, Seeds(("CALL", "Gọi điện"), ("MEETING", "Gặp mặt"),
                ("SITE_VISIT", "Đi xem dự án"), ("ZALO", "Zalo"), ("EMAIL", "Email"), ("SMS", "SMS"), ("NOTE", "Ghi chú"), ("TASK", "Việc cần làm")));
        yield return new(CrmCatalogues.ActivityOutcome, Code, "Kết quả hoạt động chăm sóc",
            "Kết quả ghi khi hoàn thành hoạt động (không bắt buộc). Doanh nghiệp tự khai báo.", AllowCustomItems: true, AllowChildren: false,
            AllowColor: true, []);
        yield return new(CrmCatalogues.CustomerSegment, Code, "Phân khúc khách hàng",
            "Phân khúc gắn trên hồ sơ khách hàng; chính sách bán hàng có thể nêu mã phân khúc làm điều kiện (mã không đổi nên chính sách vẫn đúng).",
            AllowCustomItems: true, AllowChildren: false, AllowColor: true, []);
        // ADR-088: why a lead / opportunity was lost – required when closing as lost; tenants add detail reasons under a group (2 levels).
        yield return new(CrmCatalogues.LostReason, Code, "Lý do mất lead / thua cơ hội",
            "Bắt buộc khi đóng lead hoặc cơ hội là mất / thua. Chỉ dùng để thống kê; mục ngừng dùng không chọn được nữa nhưng hồ sơ cũ giữ nguyên.",
            AllowCustomItems: true, AllowChildren: true, AllowColor: true, Seeds(("PRICE", "Giá"), ("LOCATION", "Vị trí"), ("LEGAL", "Pháp lý"),
                ("FINANCE", "Tài chính / không vay được"), ("OTHER_PROJECT", "Chọn dự án khác"), ("UNREACHABLE", "Không liên lạc được"), ("OTHER", "Khác")));
        yield return new(CrmCatalogues.CustomerTag, Code, "Thẻ khách hàng",
            "Thẻ gắn trên hồ sơ khách hàng để phân nhóm và lọc danh sách (một khách nhiều thẻ, có màu). Doanh nghiệp tự khai báo.",
            AllowCustomItems: true, AllowChildren: false, AllowColor: true, []);
        // ADR-096 (BQ-180): mandatory reason when a lead is marked unqualified – the expert's 7 reasons; tenants may add more.
        yield return new(CrmCatalogues.LeadUnqualifiedReason, Code, "Lý do lead không đạt",
            "Bắt buộc khi đánh dấu lead không đạt (không đủ điều kiện). Dùng để thống kê chất lượng nguồn lead.",
            AllowCustomItems: true, AllowChildren: false, AllowColor: false, Seeds(("WRONG_NUMBER", "Sai số / không liên lạc được"),
                ("NO_NEED", "Không có nhu cầu"), ("NO_BUDGET", "Không đủ tài chính"), ("BROKER_COMPETITOR", "Môi giới / đối thủ"),
                ("DUPLICATE", "Trùng"), ("OUT_OF_AREA", "Ngoài khu vực"), ("OTHER", "Khác")));
        // ADR-096 (BQ-174): lead tags – set by users or by the SET_FIELD automation action (whitelist). Tenants declare them.
        yield return new(CrmCatalogues.LeadTag, Code, "Thẻ lead",
            "Thẻ gắn trên lead để phân nhóm (có thể do quy tắc tự động hoá gắn). Doanh nghiệp tự khai báo.",
            AllowCustomItems: true, AllowChildren: false, AllowColor: true, []);
    }

    public static IServiceCollection AddCrmModule(this IServiceCollection services)
    {
        services.AddScoped<IMessageAutomationRunner, BirthdayAutomation>();
        services.AddScoped<CustomerProtectionService>();   // LD-006
        services.AddScoped<ICustomerProtection>(sp => sp.GetRequiredService<CustomerProtectionService>());
        services.AddScoped<CustomerService>();
        services.AddScoped<LeadService>();
        services.AddScoped<OpportunityService>();   // ADR-116
        services.AddScoped<IOpportunityDeals, OpportunityDeals>();
        services.AddScoped<ICrmFunnelSource, CrmFunnelSource>();
        services.AddScoped<ICustomFieldEntityAccess, CustomerCustomFieldAccess>();
        services.AddScoped<ICustomFieldEntityAccess, LeadCustomFieldAccess>();
        services.AddScoped<IAiTool, LeadListTool>();
        services.AddScoped<IAiContextEntityResolver, CustomerContextResolver>();
        services.AddScoped<IAiContextEntityResolver, LeadContextResolver>();
        services.AddScoped<IAiContextEntityResolver, OpportunityContextResolver>();
        services.AddScoped<ICustomerDirectory, CustomerDirectory>();
        services.AddScoped<ICustomerDocumentData, CustomerDocumentData>();   // ADR-085
        services.AddScoped<ILeadStatistics, LeadStatistics>();
        // ADR-081: lead triggers, consent-checked customer messages and follow-up tasks for tenant-configured automation rules.
        services.AddScoped<IAutomationTriggerSource, CrmAutomationTriggers>();
        services.AddScoped<IAutomationCustomerChannel, AutomationCustomerChannel>();
        services.AddScoped<IAutomationTaskWriter, AutomationTaskWriter>();
        services.AddScoped<IAutomationFieldWriter, AutomationFieldWriter>();
        return services;
    }
}
