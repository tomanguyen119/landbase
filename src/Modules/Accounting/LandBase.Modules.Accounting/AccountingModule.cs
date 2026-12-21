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
        // ADR-097 – payables, payments, cash and bank, refunds
        new(FinancePermissions.CashView, Code, "Xem quỹ / tài khoản ngân hàng, sổ quỹ, sao kê, dòng tiền thực tế"),
        new(FinancePermissions.CashManage, Code, "Khai báo / ngưng quỹ tiền mặt và tài khoản ngân hàng của pháp nhân", PermissionRisk.Sensitive),
        new(FinancePermissions.StatementManage, Code, "Nhập sao kê ngân hàng, xác nhận / bỏ qua đối chiếu", PermissionRisk.Sensitive),
        new(FinancePermissions.PayableView, Code, "Xem công nợ phải trả, tuổi nợ, sổ chi tiết nhà cung cấp"),
        new(FinancePermissions.PaymentView, Code, "Xem đề nghị thanh toán, phiếu chi, đề nghị hoàn tiền"),
        new(FinancePermissions.PaymentRequest, Code, "Lập / trình / hủy đề nghị thanh toán", PermissionRisk.Sensitive),
        new(FinancePermissions.PaymentApprove, Code, "Duyệt đề nghị thanh toán (không phải người lập)", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(FinancePermissions.PaymentExecute, Code, "Lập phiếu chi / ủy nhiệm chi từ đề nghị đã duyệt, đảo phiếu chi", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(FinancePermissions.RefundRequest, Code, "Lập / trình / hủy đề nghị hoàn tiền khách hàng", PermissionRisk.Sensitive),
        new(FinancePermissions.RefundApprove, Code, "Duyệt hoàn tiền khách hàng (không phải người lập)", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(FinancePermissions.SettingsManage, Code, "Cấu hình dung sai đối chiếu 3 chiều và kiểm soát ngân sách khi chi", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        registry.AddWorkflowDocumentType(Finance.PaymentRequestWorkflowHandler.Registration);
        registry.AddWorkflowDocumentType(Finance.RefundWorkflowHandler.Registration);
    }

    public static IServiceCollection AddAccountingModule(this IServiceCollection services)
    {
        services.AddScoped<LedgerService>();
        services.AddScoped<LandBase.Modules.Accounting.Contracts.IPostingSourceStatus, PostingSourceStatus>();   // ADR-080
        services.AddScoped<IAiTool, TrialBalanceTool>();
        services.AddScoped<IAiContextEntityResolver, JournalEntryContextResolver>();
        // ADR-097
        services.AddScoped<Finance.CashAccountService>();
        services.AddScoped<ICashAccountDirectory, Finance.CashAccountDirectory>();
        services.AddScoped<Finance.PayablesSettingsService>();
        services.AddScoped<Finance.PaymentService>();
        services.AddScoped<Finance.RefundService>();
        services.AddScoped<Finance.StatementService>();
        services.AddScoped<Finance.PayablesReportService>();
        services.AddScoped<Finance.ProjectFinancePositionService>();   // ADR-117 project finance position (read only)
        services.AddScoped<IWorkflowDocumentHandler, Finance.PaymentRequestWorkflowHandler>();
        services.AddScoped<IWorkflowDocumentHandler, Finance.RefundWorkflowHandler>();
        services.AddScoped<IPostingSource>(sp => new Finance.PaymentPostingSource(sp.GetRequiredService<IDbSession>(), PostingSourceTypes.SupplierPayment));
        services.AddScoped<IPostingSource>(sp => new Finance.PaymentPostingSource(sp.GetRequiredService<IDbSession>(), PostingSourceTypes.CustomerRefund));
        services.AddScoped<IAiTool, ApAgingTool>();
        services.AddScoped<IAiTool, CashPositionTool>();
        return services;
    }
}
