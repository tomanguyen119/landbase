using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LandBase.Modules.Sales;

/// <summary>M09 – registration (01 §3.1, ADR-017). Permissions as 05 §7.4; rules have no default value (BQ-12, BQ-13, BQ-14, BQ-36).</summary>
public static class SalesModule
{
    public const string Code = "M09";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(SalesPermissions.TransactionView, Code, "Xem giao dịch bán hàng, giữ chỗ"),
        new(SalesPermissions.Hold, Code, "Giữ chỗ căn cho khách hàng", PermissionRisk.Sensitive),
        new(SalesPermissions.HoldRelease, Code, "Hủy giữ chỗ của người khác, thao tác thay người bán", PermissionRisk.Sensitive),
        new(SalesPermissions.HoldExtend, Code, "Gia hạn giữ chỗ (trong giới hạn quy tắc)", PermissionRisk.Sensitive),
        new(SalesPermissions.HoldApprove, Code, "Duyệt giữ chỗ khi chính sách giữ chỗ yêu cầu duyệt (LD-001)", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(SalesPermissions.PartyManage, Code, "Khai báo đồng sở hữu / bên giao dịch"),
        new(SalesPermissions.QuotationView, Code, "Xem báo giá"),
        new(SalesPermissions.QuotationCreate, Code, "Lập, trình, hủy báo giá"),
        new(SalesPermissions.QuotationAccept, Code, "Ghi nhận khách chấp nhận báo giá", PermissionRisk.Sensitive),
        new(SalesPermissions.QuotationApprove, Code, "Duyệt chiết khấu báo giá vượt ngưỡng", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(SalesPermissions.DepositView, Code, "Xem phiếu đặt cọc"),
        new(SalesPermissions.DepositCreate, Code, "Lập phiếu đặt cọc (giữ chỗ → đặt chỗ)", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(SalesPermissions.CancellationView, Code, "Xem đề nghị hủy giao dịch"),
        new(SalesPermissions.CancellationCreate, Code, "Lập, trình, bỏ đề nghị hủy giao dịch", PermissionRisk.Sensitive),
        new(SalesPermissions.CancellationApprove, Code, "Duyệt hủy giao dịch", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(SalesPermissions.SwapView, Code, "Xem đề nghị đổi căn"),
        new(SalesPermissions.SwapCreate, Code, "Lập (giữ căn đích), trình, bỏ đề nghị đổi căn", PermissionRisk.Sensitive),
        new(SalesPermissions.SwapApprove, Code, "Duyệt đổi căn", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(SalesPermissions.ReportView, Code, "Xem phễu bán hàng, tỷ lệ chuyển đổi, số liệu theo người bán (ADR-116)"),
    ];

    public static IEnumerable<BusinessRuleDefinition> RuleDefinitions() =>
    [
        new(SalesRules.HoldPolicy, "SALES", "Chính sách giữ chỗ",
            "Thời gian giữ chỗ (giờ), số giữ chỗ đang hiệu lực tối đa mỗi người bán / mỗi đại lý, có cho thu tiền giữ chỗ không, có hàng chờ không, " +
            "gia hạn, có cần duyệt giữ chỗ không (requireApproval: căn vẫn bị khóa ngay, workflow SAL_HOLD duyệt; mặc định không). Chưa cấu hình thì " +
            "không giữ chỗ (BQ-12). Thu tiền giữ chỗ và hàng chờ chưa hỗ trợ ở lát này.",
            SalesPolicies.HoldPolicySchema, "LEGAL_ENTITY,PROJECT", Code),
        new(SalesRules.QuotationPolicy, "SALES", "Hiệu lực báo giá",
            "Số giờ báo giá có hiệu lực kể từ khi phát hành. Chưa cấu hình thì không lập báo giá.",
            SalesPolicies.QuotationPolicySchema, "LEGAL_ENTITY,PROJECT", Code),
        new(SalesRules.DiscountApproval, "SALES", "Thẩm quyền duyệt chiết khấu báo giá",
            "Bậc chiết khấu (% trên giá niêm yết) và vai trò phê duyệt; NONE = không cần duyệt. Vượt bậc cao nhất thì không được lập; chiết khấu nhập tay " +
            "luôn cần duyệt (BQ-13).",
            SalesPolicies.DiscountApprovalSchema, "LEGAL_ENTITY,PROJECT", Code),
        new(SalesRules.DepositPolicy, "SALES", "Chính sách đặt cọc",
            "Cơ sở tính và tỷ lệ cọc tối đa, số ngày nộp cọc, số ngày phải ký hợp đồng, có bắt buộc giấy tờ đã xác minh không, quy tắc mất cọc (mô tả). " +
            "Tùy chọn: mức cọc tối thiểu (minAmount, VND), số giờ ân hạn nộp cọc (paymentGraceHours, mặc định 0), tự hủy đề nghị cọc chưa thu tiền khi " +
            "quá hạn + ân hạn (autoExpireUnpaid, mặc định có – LD-003). Pháp chế xác nhận theo luật hiện hành (BQ-14, BQ-36). Không có giá trị mặc định.",
            SalesPolicies.DepositPolicySchema, "LEGAL_ENTITY,PROJECT", Code),
        new(SalesRules.SalesFlow, "SALES", "Luồng bán hàng",
            "skipHold = true: doanh nghiệp không dùng giữ chỗ – người bán lập đề nghị cọc trực tiếp cho căn đang mở bán (hệ thống tự ghi giữ chỗ 0 phút " +
            "để giữ chuỗi trạng thái HOLD → BOOKED). Vẫn kiểm cổng mở bán ≥ DEPOSIT, trần cọc, khách hàng và giấy tờ. Chưa cấu hình = có giữ chỗ (LD-060 G-C).",
            SalesPolicies.SalesFlowSchema, "LEGAL_ENTITY,PROJECT", Code, BlockingWhenMissing: false),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        foreach (var r in RuleDefinitions()) registry.AddRuleDefinition(r);
        registry.AddWorkflowDocumentType(QuotationWorkflowHandler.Registration);
        registry.AddWorkflowDocumentType(CancellationWorkflowHandler.Registration);
        registry.AddWorkflowDocumentType(SwapWorkflowHandler.Registration);
        registry.AddWorkflowDocumentType(HoldWorkflowHandler.Registration);
    }

    public static IServiceCollection AddSalesModule(this IServiceCollection services)
    {
        services.AddScoped<IAutomationTriggerSource, SalesAutomationTriggers>();   // ADR-081 automation triggers
        services.AddScoped<PromotionLedger>();
        services.AddScoped<PromotionFacts>();
        services.AddScoped<PromotionService>();
        services.AddScoped<SalesRuleGate>();   // LD-060 / ADR-124: SAL.HOLD.CREATE, SAL.DEPOSIT.CREATE, SAL.DISCOUNT.APPLY
        services.AddScoped<TransactionService>();
        services.AddScoped<CustomerPortalSales>();
        services.AddScoped<AgencyPortalSales>();
        services.AddScoped<IAiTool, TransactionListTool>();
        services.AddScoped<IAiContextEntityResolver, TransactionContextResolver>();
        services.AddScoped<IAiContextEntityResolver, QuotationContextResolver>();
        services.AddScoped<QuotationService>();
        services.AddScoped<ISalesPaymentMethodChange>(sp => sp.GetRequiredService<QuotationService>());   // ADR-090
        services.AddScoped<DefaultPaymentMethodRepricer>();
        services.TryAddScoped<IPaymentMethodRepricer, FormulaPaymentMethodRepricer>();   // ADR-090 seam: the method's price formula (ADR-092), else the default
        services.AddScoped<DepositService>();
        services.AddScoped<HoldExpirer>();
        services.AddScoped<CancellationService>();
        services.AddScoped<SwapService>();
        services.AddScoped<SalesFunnelService>();   // ADR-116
        services.AddScoped<ISalesTransactionDirectory, SalesTransactionDirectory>();
        services.AddScoped<LandBase.Modules.Crm.Contracts.IOpportunityDealCheck, OpportunityDealCheck>();
        services.AddScoped<IAgencySalesFeed, AgencySalesFeed>();
        services.AddScoped<IDepositCollection, DepositCollection>();
        services.AddScoped<ISalesContracting, SalesContracting>();
        services.AddScoped<ISalesDocumentData, SalesDocumentData>();   // ADR-085
        services.AddScoped<IWorkflowDocumentHandler, QuotationWorkflowHandler>();
        services.AddScoped<IWorkflowDocumentHandler, CancellationWorkflowHandler>();
        services.AddScoped<IWorkflowDocumentHandler, SwapWorkflowHandler>();
        services.AddScoped<IWorkflowDocumentHandler, HoldWorkflowHandler>();
        return services;
    }

    /// <summary>Worker only: hold expiry and unpaid deposit expiry (need M06's status service, registered by AddPropertyJobs, and M12's
    /// AddCollectionJobs).</summary>
    public static IServiceCollection AddSalesJobs(this IServiceCollection services)
    {
        services.AddScoped<PromotionLedger>();
        services.AddScoped<HoldExpirer>();
        // Read side used by the agency commission job (ADR-076); IDbSession only.
        services.AddScoped<IAgencySalesFeed, AgencySalesFeed>();
        services.AddScheduledJob<HoldExpiryJob>(HoldExpiryJob.JobId, "* * * * *", "Hết hạn giữ chỗ: trả căn về sẵn sàng bán, đóng giao dịch");
        // LD-003: needs IUnpaidDepositCollection (AddCollectionJobs) and IBusinessRules (resolved per run, in the job's scope).
        services.AddScoped<UnpaidDepositExpirer>();
        services.AddScheduledJob<DepositExpiryJob>(DepositExpiryJob.JobId, "*/5 * * * *",
            "Hủy đề nghị cọc chưa thu tiền quá hạn nộp + ân hạn (LD-003): giao dịch hết hạn, căn về sẵn sàng bán; không đụng cọc đã có tiền / phiếu thu chờ");
        return services;
    }
}
