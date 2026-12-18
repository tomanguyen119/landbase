using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.CustomerService.Contracts;
using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.CustomerService;

/// <summary>M13 – registration (01 §3.1, ADR-027). Permissions as 05 §7 cs.*; the customer portal comes later.</summary>
public static class CustomerServiceModule
{
    public const string Code = "M13";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(CustomerServicePermissions.TicketView, Code, "Xem ticket chăm sóc khách hàng"),
        new(CustomerServicePermissions.TicketCreate, Code, "Ghi nhận yêu cầu / khiếu nại của khách hàng"),
        new(CustomerServicePermissions.TicketManage, Code, "Phân công, xử lý, trả lời, giải quyết, đóng (khi khách xác nhận), hủy ticket", PermissionRisk.Sensitive),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        registry.AddRuleDefinition(new BusinessRuleDefinition(
            RuleCode: CustomerServiceRules.TicketSla, Category: "CRM", Name: "SLA phản hồi và xử lý ticket chăm sóc khách hàng",
            Description: "Số giờ tối đa để phản hồi lần đầu và để giải quyết, theo mức ưu tiên (LOW / NORMAL / HIGH / URGENT). Hạn được tính khi tạo " +
                         "ticket và không đổi. Chưa cấu hình (hoặc thiếu mức ưu tiên) thì ticket không có hạn (không chặn) – BQ-132.",
            ValueSchemaJson: TicketService.SlaSchema, AllowedScopes: "LEGAL_ENTITY,PROJECT", OwnerModule: Code, BlockingWhenMissing: false));
    }

    public static IServiceCollection AddCustomerServiceModule(this IServiceCollection services)
    {
        services.AddScoped<IAutomationTriggerSource, TicketAutomationTriggers>();   // ADR-081 automation triggers
        services.AddScoped<TicketService>();
        services.AddScoped<TicketDraftService>();
        services.AddScoped<IAiTool, TicketListTool>();
        services.AddScoped<IAiContextEntityResolver, TicketContextResolver>();
        return services;
    }
}
