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
        // Late-payment penalties (ADR-082, BQ-18): no default policy; nothing is charged, posted or added to receivables automatically.
        new(CollectionPermissions.PenaltyView, Code, "Xem chính sách phạt chậm thanh toán, tính thử, thông báo phạt"),
        new(CollectionPermissions.PenaltyPolicyManage, Code, "Lập / gửi duyệt phiên bản chính sách phạt chậm thanh toán (chưa áp dụng khi chưa duyệt)",
            PermissionRisk.Sensitive),
        new(CollectionPermissions.PenaltyPolicyApprove, Code, "Duyệt (workflow LATE_PENALTY_POLICY) / ngưng chính sách phạt chậm thanh toán – không phải người lập",
            PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(CollectionPermissions.PenaltyNoticeManage, Code, "Lập thông báo phạt cho một kỳ, phát hành thông báo đã duyệt, hủy nháp, đề nghị miễn phạt",
            PermissionRisk.Sensitive),
        new(CollectionPermissions.PenaltyNoticeApprove, Code, "Duyệt thông báo phạt do người khác lập", PermissionRisk.Critical, RequiresStepUp: true,
            HumanOnly: true),
        new(CollectionPermissions.PenaltyWaiveApprove, Code, "Duyệt / từ chối miễn phạt do người khác đề nghị", PermissionRisk.Critical, RequiresStepUp: true,
            HumanOnly: true),
    ];

    public static IEnumerable<BusinessRuleDefinition> RuleDefinitions() =>
    [
        new(CollectionRules.AllocationOrder, "COLLECTION", "Thứ tự phân bổ tiền thu vào đợt thanh toán theo hợp đồng",
            "Tiền đã xác nhận được tự phân bổ vào các đợt đến hạn của các thành phần nêu trong quy tắc, hạn sớm trước rồi số đợt (DUE_DATE_THEN_SEQ); " +
            "allowPrepayment cho phép trả trước đợt chưa đến hạn. Phí bảo trì và lãi chậm trả không tự phân bổ. Kế toán trưởng xác nhận (BQ-63). " +
            "Chưa cấu hình thì tiền chờ phân bổ tay.", AllocationOrder.Schema, "LEGAL_ENTITY,PROJECT", Code, BlockingWhenMissing: false),
        LatePenaltySettings.Definition,   // ADR-095 (BQ-175): defaults when not configured, pending legal / chief accountant sign-off
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        foreach (var r in RuleDefinitions()) registry.AddRuleDefinition(r);
        registry.AddWorkflowDocumentType(PenaltyPolicyWorkflow.Registration);
    }

    public static IServiceCollection AddCollectionModule(this IServiceCollection services)
    {
        services.AddScoped<IAutomationTriggerSource, CollectionAutomationTriggers>();   // ADR-081 automation triggers
        services.AddScoped<IDocumentMergeSource, CollectionDocumentSources>();   // ADR-085 document generation
        services.AddScoped<IFormulaFieldSource, CollectionFormulaFields>();   // ADR-094 money collected to date for price formulas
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
        services.AddScoped<IAiContextEntityResolver, PaymentScheduleContextResolver>();
        services.AddScoped<ICollectionQuery, CollectionQuery>();
        services.AddScoped<IUnpaidDepositCollection, UnpaidDepositCollection>();   // LD-003 unpaid deposit expiry (M09 job)
        services.AddScoped<IReceiptLedger, ReceiptLedger>();
        services.AddScoped<ICollectionPosition, CollectionPosition>();   // ADR-117 project finance position   // ADR-097 cash books, bank reconciliation
        services.AddScoped<IPenaltyPolicyDirectory, PenaltyPolicyDirectory>();   // ADR-089 payment method → penalty policy
        services.AddScoped<PenaltyPolicyService>();
        services.AddScoped<PenaltyNoticeService>();
        services.AddScoped<IWorkflowDocumentHandler, PenaltyPolicyWorkflow>();
        return services;
    }

    /// <summary>Worker only: date-driven installment statuses (no other dependency).</summary>
    public static IServiceCollection AddCollectionJobs(this IServiceCollection services)
    {
        services.AddScheduledJob<InstallmentStatusJob>(InstallmentStatusJob.JobId, "15 17 * * *",
            "Trạng thái đợt thanh toán theo ngày (00:15 giờ VN): chưa đến hạn → đến hạn → quá hạn (03 §3.8)");
        // Read side used by the agency commission job (ADR-076); IDbSession only.
        services.AddScoped<ICollectionQuery, CollectionQuery>();
        // LD-003: money state and deposit schedule closing for the unpaid deposit expiry job of M09; IDbSession only.
        services.AddScoped<IUnpaidDepositCollection, UnpaidDepositCollection>();
        return services;
    }
}
