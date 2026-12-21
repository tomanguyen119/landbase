using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Contract.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Contract;

/// <summary>M11 – registration (01 §3.1, ADR-020). Permissions as 05 §7 ctr.*; SAL_DEPOSIT_OFFSET has no default (BQ-65).</summary>
public static class ContractModule
{
    public const string Code = "M11";

    public const string DepositOffsetSchema =
        """{"type":"object","required":["offsetInto"],"properties":{"offsetInto":{"enum":["PRINCIPAL_IN_SEQUENCE"]},"note":{"type":"string","maxLength":1000}}}""";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(ContractPermissions.TemplateView, Code, "Xem mẫu hợp đồng"),
        new(ContractPermissions.TemplateManage, Code, "Soạn, trình, bỏ, ngừng dùng mẫu hợp đồng", PermissionRisk.Sensitive),
        new(ContractPermissions.TemplateApprove, Code, "Duyệt mẫu hợp đồng (pháp chế)", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(ContractPermissions.ContractView, Code, "Xem hợp đồng, phiên bản, kết quả kiểm tra"),
        new(ContractPermissions.ContractCreate, Code, "Soạn hợp đồng từ giao dịch đã cọc, lập phiên bản, chuyển rà soát, hủy hợp đồng chưa ký",
            PermissionRisk.Sensitive),
        new(ContractPermissions.ContractCheck, Code, "Chạy 10 kiểm tra hợp đồng"),
        new(ContractPermissions.ContractLegalReview, Code, "Rà soát pháp lý hợp đồng (không phải người soạn)", PermissionRisk.Sensitive),
        new(ContractPermissions.ContractApprove, Code, "Duyệt hợp đồng mua bán", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(ContractPermissions.ContractSignRecord, Code, "Ghi nhận ngày ký và bản hợp đồng đã ký (ký tay)", PermissionRisk.Sensitive),
        new(ContractPermissions.ContractSignVerify, Code, "Xác nhận bản ký khớp phiên bản đã duyệt – hợp đồng có hiệu lực, lập lịch thanh toán theo HĐ",
            PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        // ADR-090 payment method change after the quotation was accepted
        new(ContractPermissions.PaymentMethodChangeRequest, Code, "Đề nghị đổi phương thức thanh toán của giao dịch (tính lại, so sánh, trình duyệt, rút)",
            PermissionRisk.Sensitive),
        new(ContractPermissions.PaymentMethodChangeApprove, Code, "Duyệt đổi phương thức thanh toán (thay báo giá / phụ lục hợp đồng)", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
    ];

    public static IEnumerable<BusinessRuleDefinition> RuleDefinitions() =>
    [
        new(ContractRules.DepositOffset, "SALES", "Cách trừ tiền cọc vào lịch thanh toán hợp đồng",
            "Tiền cọc đã nộp được trừ vào các đợt gốc theo thứ tự (PRINCIPAL_IN_SEQUENCE). Pháp chế / kế toán xác nhận (BQ-65). Chưa cấu hình thì " +
            "không soạn / ký hợp đồng.", DepositOffsetSchema, "LEGAL_ENTITY,PROJECT", Code),
        // ADR-094 (BQ-200): how far back the signing date of a payment method amendment may be recorded. Not configured = 30 days (expert's
        // recommendation, awaiting the business's sign-off).
        new(ContractRules.PaymentMethodChangeSettings, "SALES", "Thiết lập đổi phương thức thanh toán",
            "maxBackdateDays: số ngày tối đa được ghi nhận ngày ký phụ lục đổi phương thức ở quá khứ (ký giấy trước, nhập sau). Vượt mức thì từ chối " +
            "(PMC_SIGNED_DATE_TOO_OLD). Chưa cấu hình = 30 ngày.", PaymentMethodChangeSettingsSchema, "LEGAL_ENTITY,PROJECT", Code, BlockingWhenMissing: false),
    ];

    public const string PaymentMethodChangeSettingsSchema =
        """{"type":"object","required":["maxBackdateDays"],"properties":{"maxBackdateDays":{"type":"integer","minimum":0,"maximum":3650}}}""";

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        foreach (var r in RuleDefinitions()) registry.AddRuleDefinition(r);
        registry.AddWorkflowDocumentType(TemplateWorkflowHandler.Registration);
        registry.AddWorkflowDocumentType(ContractWorkflowHandler.Registration);
        registry.AddWorkflowDocumentType(DocTemplateWorkflowHandler.Registration);   // ADR-085 merge templates
        registry.AddWorkflowDocumentType(PaymentMethodChangeWorkflowHandler.Registration);   // ADR-090
    }

    public static IServiceCollection AddContractModule(this IServiceCollection services)
    {
        services.AddScoped<IAutomationTriggerSource, ContractAutomationTriggers>();   // ADR-081 automation triggers
        services.AddScoped<TemplateService>();
        // ADR-099 AI read tools and screen context
        services.AddScoped<IAiTool, ContractListTool>();
        services.AddScoped<IAiTool, ContractDetailTool>();
        services.AddScoped<IAiContextEntityResolver, ContractContextResolver>();
        services.AddScoped<ContractChecker>();
        services.AddScoped<ContractService>();
        services.AddScoped<ContractOverviewService>();
        services.AddScoped<PaymentMethodChangeService>();   // ADR-090
        services.AddScoped<IWorkflowDocumentHandler, PaymentMethodChangeWorkflowHandler>();
        services.AddScoped<ICustomFieldEntityAccess, ContractCustomFieldAccess>();
        services.AddScoped<IContractDirectory, ContractDirectory>();
        services.AddScoped<IContractPortfolio, ContractPortfolioQuery>();   // ADR-117 project finance position
        services.AddScoped<IWorkflowDocumentHandler, TemplateWorkflowHandler>();
        services.AddScoped<IWorkflowDocumentHandler, ContractWorkflowHandler>();
        // ADR-085 document generation from merge templates
        services.AddScoped<IWorkflowDocumentHandler, DocTemplateWorkflowHandler>();
        services.AddScoped<IDocumentMergeSource, ContractDocumentSources>();
        services.AddScoped<DocumentDataComposer>();
        services.AddScoped<DocumentGenerationService>();
        services.AddScoped<NumberWordsSettings>();
        return services;
    }
}
