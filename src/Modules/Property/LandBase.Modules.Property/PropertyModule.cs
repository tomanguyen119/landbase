using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Property;

/// <summary>A project with properties is not deleted (06 §3.5 PRJ_HAS_PROPERTIES).</summary>
internal sealed class ProjectHasPropertiesGuard(IDbSession db) : RepositoryBase(db), IProjectDeletionGuard
{
    public async Task<(string Code, string Message)?> BlockAsync(long projectId, CancellationToken ct = default) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM prop.Property WHERE ProjectId = @projectId AND IsDeleted = 0;", new { projectId }) > 0
            ? ("PRJ_HAS_PROPERTIES", "Dự án đã có sản phẩm, không xóa được.")
            : null;
}

/// <summary>M06 – registration (01 §3.1).</summary>
public static class PropertyModule
{
    public const string Code = "M06";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(PropertyPermissions.View, Code, "Giỏ hàng, trạng thái sản phẩm"),
        new(PropertyPermissions.Manage, Code, "Tạo/sửa thuộc tính sản phẩm"),
        new(PropertyPermissions.Import, Code, "Nhập sản phẩm hàng loạt", PermissionRisk.Sensitive),
        new(PropertyPermissions.Lock, Code, "Khóa/mở khóa quỹ căn (LOCKED)", PermissionRisk.Sensitive),
        new(PropertyPermissions.Suspend, Code, "Tạm ngưng / tiếp tục giao dịch căn chưa bán (SUSPENDED: tranh chấp, thế chấp, điều chỉnh thiết kế…)",
            PermissionRisk.Sensitive),
        new(PropertyPermissions.Release, Code, "Mở bán (cần cổng mở bán ≥ HOLD và giá hiệu lực)", PermissionRisk.Sensitive),
        new(PropertyPermissions.Rerelease, Code, "Mở bán lại căn đã hủy giao dịch/thanh lý", PermissionRisk.Critical, RequiresStepUp: true),
        new(PropertyPermissions.TypeManage, Code, "Danh mục loại sản phẩm"),
        new(PropertyPermissions.StatusChange, Code, "Đổi tay một chiều trạng thái được cấu hình cho phép (có lý do)", PermissionRisk.Sensitive,
            RequiresStepUp: true),
        new(PropertyPermissions.StatusConfigManage, Code, "Cấu hình máy trạng thái đa chiều", PermissionRisk.Critical, RequiresStepUp: true),
        new(PropertyPermissions.PriceListView, Code, "Xem bảng giá đang/đã hiệu lực"),
        new(PropertyPermissions.PriceListUnreleasedView, Code, "Xem bảng giá chưa công bố (nháp, chờ duyệt, chưa hiệu lực)", PermissionRisk.Sensitive),
        new(PropertyPermissions.PriceListManage, Code, "Lập/sửa bảng giá nháp, trình duyệt", PermissionRisk.Sensitive),
        new(PropertyPermissions.PriceListApprove, Code, "Duyệt bảng giá (không phải AI)", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(PropertyPermissions.SalesPolicyView, Code, "Xem chính sách bán hàng, xem thử chính sách áp dụng"),
        new(PropertyPermissions.SalesPolicyManage, Code, "Lập/sửa chính sách bán hàng nháp, trình duyệt", PermissionRisk.Sensitive),
        new(PropertyPermissions.SalesPolicyApprove, Code, "Duyệt/ngừng áp dụng chính sách bán hàng (không phải AI)", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
        new(PropertyPermissions.PaymentPlanView, Code, "Xem phương thức thanh toán (mẫu lịch thanh toán), xem thử lịch"),
        new(PropertyPermissions.PaymentPlanManage, Code, "Lập/sửa phương thức thanh toán nháp (tiến độ, câu chữ đến hạn, chính sách phạt), trình duyệt", PermissionRisk.Sensitive),
        new(PropertyPermissions.PaymentPlanApprove, Code, "Duyệt/ngừng áp dụng phương thức thanh toán (không phải AI)", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
    ];

    /// <summary>Approved rule values the price calculator needs (02 §2.1, ADR-005): no default – an unconfigured rule blocks pricing.</summary>
    public static IEnumerable<BusinessRuleDefinition> RuleDefinitions() =>
    [
        new(RulePricer.VatRuleCode, "TAX", "Thuế GTGT bán sản phẩm",
            "Thuế suất GTGT (%) và cách trừ giá trị quyền sử dụng đất khỏi giá tính thuế (PER_LINE_INPUT: nhập theo từng căn; NONE: không trừ). " +
            "Do kế toán trưởng/tư vấn thuế xác nhận (BQ-20, BQ-28).",
            """{"type":"object","required":["ratePct","landDeductionMethod"],"properties":{"ratePct":{"type":"number","minimum":0,"maximum":100},"landDeductionMethod":{"enum":["PER_LINE_INPUT","NONE"]},"invoiceTiming":{"type":"string"}}}""",
            "LEGAL_ENTITY,PROJECT,PROPERTY_TYPE", "M06"),
        new(RulePricer.MaintenanceRuleCode, "ACCOUNTING", "Kinh phí bảo trì",
            "Tỷ lệ (%) kinh phí bảo trì tính trên giá bán chưa thuế; loại sản phẩm không thu thì cấu hình 0 (BQ-21).",
            """{"type":"object","required":["pctOfPriceExVat"],"properties":{"pctOfPriceExVat":{"type":"number","minimum":0,"maximum":100},"collectedAtInstallment":{"type":"string"}}}""",
            "LEGAL_ENTITY,PROJECT,PROPERTY_TYPE", "M06"),
        new(PaymentPlanService.CapsRuleCode, "COLLECTION", "Trần thu tiền theo tiến độ",
            "Tỷ lệ tối đa (%) được thu ở đợt đầu, trước bàn giao, trước khi cấp giấy chứng nhận; cọc có tính vào đợt đầu không; phí bảo trì có loại trừ " +
            "không; cơ sở tính (giá chưa VAT hoặc tổng). ADR-094 (BQ-187): trần cọc (depositMaxPct), trần trước bàn giao khi bên bán có vốn đầu tư " +
            "nước ngoài (foreignInvestedBeforeHandoverMaxPct) và căn cứ pháp lý (legalReference) – kiểm khi đổi phương thức thanh toán trên giá mới. " +
            "Mỗi phiên bản có ngày hiệu lực: khi luật đổi (Luật KDBĐS sửa đổi hiệu lực 01/7/2027) chỉ cần phiên bản mới. Pháp chế xác nhận theo " +
            "luật hiện hành (BQ-16, BQ-17). Không có giá trị mặc định.",
            """{"type":"object","required":["firstPaymentMaxPct","beforeHandoverMaxPct","beforeCertificateMaxPct","depositCountsInFirst","maintenanceFeeExcluded","basis"],"properties":{"firstPaymentMaxPct":{"type":"number","minimum":0,"maximum":100},"beforeHandoverMaxPct":{"type":"number","minimum":0,"maximum":100},"beforeCertificateMaxPct":{"type":"number","minimum":0,"maximum":100},"depositCountsInFirst":{"type":"boolean"},"maintenanceFeeExcluded":{"type":"boolean"},"basis":{"enum":["PRICE_EX_VAT","TOTAL"]},"depositMaxPct":{"type":"number","minimum":0,"maximum":100},"foreignInvestedBeforeHandoverMaxPct":{"type":"number","minimum":0,"maximum":100},"legalReference":{"type":"string","maxLength":500}}}""",
            "LEGAL_ENTITY,PROJECT", "M06"),
        new(PromotionStackingRule.Code, "SALES", "Cộng dồn khuyến mãi",
            "Tổng chiết khấu tối đa mỗi căn (% giá niêm yết chưa VAT); vượt thì CAP (cắt ở mức tối đa) hoặc REQUIRE_APPROVAL (báo giá cần cấp duyệt " +
            "exceedApproverRole qua QUOTATION_DISCOUNT); các nhóm cộng dồn (StackGroup) được kết hợp với nhau. Không cấu hình: các nhóm khác nhau " +
            "cộng dồn như trước (ADR-083).",
            PromotionStackingRule.Schema, "LEGAL_ENTITY,PROJECT", "M06"),
        // BQ-186 (ADR-090): each business decides whether a payment method must carry a late-penalty policy; not configured = not required.
        new(PaymentPlanService.SettingsRuleCode, "SALES", "Thiết lập phương thức thanh toán",
            "requirePenaltyPolicy = true: phương thức thanh toán phải gắn chính sách phạt chậm thanh toán mới được trình / duyệt " +
            "(PROP_PAYMENT_PLAN_PENALTY_REQUIRED). Chưa cấu hình = không bắt buộc.",
            PaymentPlanService.SettingsSchema, "LEGAL_ENTITY,PROJECT", "M06", BlockingWhenMissing: false),
        // ADR-094 (BQ-198 / BQ-199): how a payment method's price formula may set the price. Not configured = the recommended defaults.
        new(PriceFormulaSettings.Code, "SALES", "Thiết lập giá theo công thức của phương thức thanh toán",
            "allowAboveListPrice (mặc định không): cho công thức ra giá cao hơn giá niêm yết (phụ thu trả chậm), khi bật bắt buộc maxAboveListPct (trần %) " +
            "và nên ghi surchargeAccounting (cách ghi nhận phần phụ thu – chỉ để thông tin, hệ thống không hạch toán; kế toán trưởng xác nhận trước khi " +
            "bật). countInDiscountApprovalLimit (mặc định không): phần giảm do công thức có tính vào hạn mức duyệt chiết khấu riêng lẻ. " +
            "countInTotalDiscountCap (mặc định có): tổng chiết khấu gồm phần do công thức tính vào tổng chiết khấu tối đa của PROP_PROMOTION_STACKING.",
            PriceFormulaSettings.Schema, "LEGAL_ENTITY,PROJECT", "M06", BlockingWhenMissing: false),
    ];

    /// <summary>Tenant-editable lists (ADR-082).</summary>
    public static IEnumerable<CatalogueTypeDefinition> Catalogues() =>
    [
        // BQ-185 (ADR-090): the due-term phrase suggested for each trigger, in the business's own words. One item per trigger (the code drives
        // which phrase is used), relabelled only; placeholders {days}, {date}, {milestone}. An unchanged item = the built-in phrase.
        new(DueTerms.CatalogueType, Code, "Câu chữ gợi ý điều kiện đến hạn",
            "Câu gợi ý cho từng loại mốc đến hạn khi lập phương thức thanh toán. Dùng {days} (số ngày), {date} (ngày dd/MM/yyyy), {milestone} " +
            "(tên mốc tiến độ). Chỉ là gợi ý: câu đã lưu trên phương thức không đổi theo.",
            AllowCustomItems: false, AllowChildren: false, AllowColor: false,
            DueTerms.DefaultTemplates.Select((d, i) => new CatalogueSeedItem(d.Key, d.Value, (i + 1) * 10)).ToList(), SystemItemsLocked: true),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        foreach (var r in RuleDefinitions()) registry.AddRuleDefinition(r);
        foreach (var c in Catalogues()) registry.AddCatalogueType(c);
        registry.AddWorkflowDocumentType(PriceListWorkflowHandler.Registration);
        registry.AddWorkflowDocumentType(SalesPolicyWorkflowHandler.Registration);
        registry.AddWorkflowDocumentType(PaymentPlanWorkflowHandler.Registration);
    }

    public static IServiceCollection AddPropertyModule(this IServiceCollection services)
    {
        services.AddScoped<IAutomationTriggerSource, PropertyAutomationTriggers>();   // ADR-081 automation triggers
        services.AddScoped<IFormulaFieldSource, PropertyFormulaFields>();   // ADR-091 system fields for formula variables
        services.AddScoped<IFormulaUsageSource, PriceFormulaUsage>();   // ADR-094 price formulas in use / notify the sales directors
        services.AddScoped<IPropertyStatusService, PropertyStatusService>();
        services.AddScoped<IProjectDeletionGuard, ProjectHasPropertiesGuard>();
        services.AddScoped<PropertyService>();
        services.AddScoped<ICustomFieldEntityAccess, PropertyCustomFieldAccess>();
        services.AddScoped<IAiTool, InventoryListTool>();
        services.AddScoped<IAiTool, InventorySummaryTool>();
        services.AddScoped<IAiTool, PriceListTool>();
        services.AddScoped<IAiContextEntityResolver, PropertyContextResolver>();
        services.AddScoped<PriceListService>();
        services.AddScoped<PriceListActivator>();
        services.AddScoped<IWorkflowDocumentHandler, PriceListWorkflowHandler>();
        services.AddScoped<SalesPolicyService>();
        services.AddScoped<PaymentPlanService>();
        services.AddScoped<IWorkflowDocumentHandler, SalesPolicyWorkflowHandler>();
        services.AddScoped<IWorkflowDocumentHandler, PaymentPlanWorkflowHandler>();
        services.AddScoped<QuotationPricing>();
        services.AddScoped<IQuotationPricing>(sp => sp.GetRequiredService<QuotationPricing>());
        services.AddScoped<IPropertySalesDirectory>(sp => sp.GetRequiredService<QuotationPricing>());
        services.AddScoped<IPropertyCounters>(sp => sp.GetRequiredService<QuotationPricing>());
        services.AddScoped<IPropertyConstructionScope>(sp => sp.GetRequiredService<QuotationPricing>());   // LD-026
        services.AddScoped<IPromotionCatalog>(sp => sp.GetRequiredService<QuotationPricing>());
        services.AddScoped<IContractScheduling, ContractScheduling>();
        services.AddScoped<IPaymentMethodDirectory, PaymentMethodDirectory>();   // ADR-089
        services.AddScoped<IPropertyTypeDirectory, PropertyTypeDirectory>();
        return services;
    }

    /// <summary>Worker only: the price activation job and what it needs (no user-facing service).</summary>
    public static IServiceCollection AddPropertyJobs(this IServiceCollection services)
    {
        services.AddScoped<IPropertyStatusService, PropertyStatusService>();
        services.AddScoped<PriceListActivator>();
        services.AddScoped<IPropertyTypeDirectory, PropertyTypeDirectory>();
        services.AddScheduledJob<PriceActivationJob>(PriceActivationJob.JobId, "*/5 * * * *",
            "Kích hoạt bảng giá đã duyệt khi đến thời điểm hiệu lực (căn chưa mở bán → sẵn sàng mở bán)");
        return services;
    }
}
