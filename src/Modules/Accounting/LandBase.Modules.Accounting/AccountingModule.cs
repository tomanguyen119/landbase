using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Accounting.Contracts;
using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Accounting;

/// <summary>M17 – registration (01 §3.1, ADR-030). Permissions as 05 §7 gl.*.</summary>
public static class AccountingModule
{
    public const string Code = "M17";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(AccountingPermissions.AccountView, Code, "Xem hệ thống tài khoản kế toán"),
        new(AccountingPermissions.AccountManage, Code, "Khai báo / sửa tài khoản kế toán của pháp nhân", PermissionRisk.Sensitive),
        new(AccountingPermissions.PeriodManage, Code, "Mở kỳ kế toán", PermissionRisk.Sensitive),
        new(AccountingPermissions.PeriodLock, Code, "Khóa kỳ kế toán (không mở lại được trong lát này)", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(AccountingPermissions.JournalView, Code, "Xem bút toán, sổ và bảng cân đối thử"),
        new(AccountingPermissions.JournalCreate, Code, "Lập, sửa, trình, hủy bút toán nháp; lập bút toán đảo", PermissionRisk.Sensitive),
        new(AccountingPermissions.PostingRuleManage, Code, "Khai báo / ngưng quy tắc định khoản tự động", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(AccountingPermissions.JournalPost, Code, "Ghi sổ / trả lại bút toán do người khác lập", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
    }

    public static IServiceCollection AddAccountingModule(this IServiceCollection services)
    {
        services.AddScoped<LedgerService>();
        services.AddScoped<LandBase.Modules.Accounting.Contracts.IPostingSourceStatus, PostingSourceStatus>();   // ADR-080
        services.AddScoped<IAiTool, TrialBalanceTool>();
        services.AddScoped<IAiContextEntityResolver, JournalEntryContextResolver>();
        return services;
    }
}
