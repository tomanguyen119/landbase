using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Collection.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Collection;

/// <summary>M12 – registration (01 §3.1, ADR-019). Permissions as 05 §7 col./pay.</summary>
public static class CollectionModule
{
    public const string Code = "M12";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(CollectionPermissions.ScheduleView, Code, "Xem lịch thanh toán, đợt thanh toán của giao dịch"),
        new(CollectionPermissions.ReminderSend, Code, "Gửi tin nhắc đến hạn thanh toán cho khách (SMS / Zalo)", PermissionRisk.Sensitive, HumanOnly: true),
        new(CollectionPermissions.ReceiptView, Code, "Xem phiếu thu"),
        new(CollectionPermissions.ReceiptCreate, Code, "Ghi nhận tiền thu (chờ xác nhận), hủy phiếu chưa xác nhận", PermissionRisk.Sensitive),
        new(CollectionPermissions.ReceiptConfirm, Code, "Xác nhận phiếu thu của người khác (đối chiếu sao kê / quỹ) – phân bổ vào đợt", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
        new(CollectionPermissions.ReceiptAllocate, Code, "Phân bổ tay số tiền chưa phân bổ của phiếu thu đã xác nhận vào đợt (không phải người bán)",
            PermissionRisk.Sensitive),
        new(CollectionPermissions.AllocationReverse, Code, "Đảo một dòng phân bổ (dòng âm, có lý do) – không phải người đã phân bổ", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
    ];

    public static IEnumerable<BusinessRuleDefinition> RuleDefinitions() =>
    [
        new(CollectionRules.AllocationOrder, "COLLECTION", "Thứ tự phân bổ tiền thu vào đợt thanh toán theo hợp đồng",
            "Tiền đã xác nhận được tự phân bổ vào các đợt đến hạn của các thành phần nêu trong quy tắc, hạn sớm trước rồi số đợt (DUE_DATE_THEN_SEQ); " +
            "allowPrepayment cho phép trả trước đợt chưa đến hạn. Phí bảo trì và lãi chậm trả không tự phân bổ. Kế toán trưởng xác nhận (BQ-63). " +
            "Chưa cấu hình thì tiền chờ phân bổ tay.", AllocationOrder.Schema, "LEGAL_ENTITY,PROJECT", Code, BlockingWhenMissing: false),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        foreach (var r in RuleDefinitions()) registry.AddRuleDefinition(r);
    }

    public static IServiceCollection AddCollectionModule(this IServiceCollection services)
    {
        services.AddScoped<IAutomationTriggerSource, CollectionAutomationTriggers>();   // ADR-081 automation triggers
        services.AddScoped<IMessageAutomationRunner, PaymentDueAutomation>();
        services.AddScoped<PaymentScheduleService>();
        services.AddScoped<IPaymentSchedules>(sp => sp.GetRequiredService<PaymentScheduleService>());
        services.AddScoped<ReceiptService>();
        services.AddScoped<LandBase.Modules.Accounting.Contracts.IPostingSource, ReceiptPostingSource>();
        services.AddScoped<InstallmentQueries>();
        services.AddScoped<PaymentReminderService>();
        services.AddScoped<ReminderDraftService>();
        services.AddScoped<CustomerPortalCollection>();
        services.AddScoped<IAiTool, InstallmentAgingTool>();
        services.AddScoped<ICollectionQuery, CollectionQuery>();
        return services;
    }

    /// <summary>Worker only: date-driven installment statuses (no other dependency).</summary>
    public static IServiceCollection AddCollectionJobs(this IServiceCollection services)
    {
        services.AddScheduledJob<InstallmentStatusJob>(InstallmentStatusJob.JobId, "15 17 * * *",
            "Trạng thái đợt thanh toán theo ngày (00:15 giờ VN): chưa đến hạn → đến hạn → quá hạn (03 §3.8)");
        // Read side used by the agency commission job (ADR-076); IDbSession only.
        services.AddScoped<ICollectionQuery, CollectionQuery>();
        return services;
    }
}
