using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Agency.Commission;
using LandBase.Modules.Accounting.Contracts;
using LandBase.Modules.Agency.Contracts;
using LandBase.Platform.Data;
using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Agency;

/// <summary>M10 – registration (01 §3.1, ADR-024). Permissions as 05 §7 agy.*; the agency portal stays off until a later slice (05 §6.2).</summary>
public static class AgencyModule
{
    public const string Code = "M10";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(AgencyPermissions.PartnerView, Code, "Xem đối tác đại lý"),
        new(AgencyPermissions.PartnerManage, Code, "Đăng ký đối tác đại lý, cập nhật thông tin liên hệ", PermissionRisk.Sensitive),
        new(AgencyPermissions.PartnerActivate, Code, "Kích hoạt / tạm ngưng / chấm dứt đối tác đại lý (không phải người đăng ký)", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
        new(AgencyPermissions.ContractView, Code, "Xem hợp đồng phân phối và phân giỏ"),
        new(AgencyPermissions.ContractManage, Code, "Lập, trình, hủy hợp đồng phân phối; ghi điều khoản hoa hồng theo hợp đồng đã ký", PermissionRisk.Sensitive),
        new(AgencyPermissions.ContractApprove, Code, "Duyệt (workflow), tạm ngưng, tiếp tục, chấm dứt hợp đồng phân phối", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
        new(AgencyPermissions.AllocationManage, Code, "Phân giỏ căn / phân khu cho hợp đồng phân phối, thu hồi phân giỏ", PermissionRisk.Sensitive),
        new(AgencyPermissions.CommissionView, Code, "Xem chính sách, dòng và bảng kê hoa hồng đại lý"),
        new(AgencyPermissions.CommissionPolicyManage, Code, "Lập chính sách hoa hồng đại lý (nháp, phiên bản mới), thử chính sách, trình duyệt", PermissionRisk.Sensitive),
        new(AgencyPermissions.CommissionPolicyApprove, Code, "Duyệt / ngừng áp dụng chính sách hoa hồng đại lý (không phải người lập)", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
        new(AgencyPermissions.CommissionStatementManage, Code, "Tính lại hoa hồng, lập / điều chỉnh / trình / hủy bảng kê",
            PermissionRisk.Sensitive),
        new(AgencyPermissions.CommissionStatementMarkPaid, Code, "Ghi đã chi bảng kê hoa hồng (kế toán thanh toán – không phải người lập / trình / duyệt)",
            PermissionRisk.Sensitive),
        new(AgencyPermissions.CommissionStatementApprove, Code, "Duyệt bảng kê hoa hồng đại lý (không phải người lập / trình)", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        foreach (var r in CommissionTax.RuleDefinitions()) registry.AddRuleDefinition(r);   // ADR-080: definitions only, no value
        registry.AddRuleDefinition(CommissionSettings.Definition);             // ADR-095: defaults apply when not configured
        registry.AddRuleDefinition(CommissionAccountingSettings.Definition);
        registry.AddWorkflowDocumentType(ContractWorkflowHandler.Registration);
        registry.AddWorkflowDocumentType(CommissionPolicyWorkflowHandler.Registration);
        registry.AddWorkflowDocumentType(CommissionStatementWorkflowHandler.Registration);
    }

    public static IServiceCollection AddAgencyModule(this IServiceCollection services)
    {
        services.AddScoped<PartnerService>();
        services.AddScoped<DistributionService>();
        // ADR-099 AI read tools and screen context
        services.AddScoped<IAiTool, AgencyPerformanceTool>();
        services.AddScoped<IAiTool, CommissionStatementListTool>();
        services.AddScoped<IAiContextEntityResolver, AgencyContractContextResolver>();
        services.AddScoped<AgencyPortal>();
        services.AddScoped<IAgencyDirectory, AgencyDirectory>();
        services.AddScoped<IWorkflowDocumentHandler, ContractWorkflowHandler>();
        services.AddScoped<AgencyDealSource>();
        services.AddScoped<IAgencyDealSource>(sp => sp.GetRequiredService<AgencyDealSource>());
        services.AddScoped<CommissionEngine>();
        services.AddScoped<CommissionPolicyService>();
        services.AddScoped<CommissionStatementService>();
        services.AddScoped<AgencyCommissionPortal>();
        // ADR-080: commission tax & accounting mechanism (parameters are approved business rules; accounts come from the posting rules (gl))
        services.AddScoped<PayeeTaxProfileService>();
        services.AddScoped<CommissionTaxParameters>();
        services.AddScoped<CommissionAccounting>();
        services.AddScoped<CommissionRecognition>();
        services.AddScoped<CommissionAccountingService>();
        foreach (var type in new[] { PostingSourceTypes.CommissionStatement, PostingSourceTypes.CommissionPayment, PostingSourceTypes.CommissionRecognition,
                     PostingSourceTypes.CommissionReversal })
            services.AddScoped<IPostingSource>(sp => new CommissionPostingSource(sp.GetRequiredService<IDbSession>(), type));
        services.AddScoped<IWorkflowDocumentHandler, CommissionPolicyWorkflowHandler>();
        services.AddScoped<IWorkflowDocumentHandler, CommissionStatementWorkflowHandler>();
        return services;
    }

    /// <summary>Worker only: hourly commission recalculation (needs AddSalesJobs, AddPropertyJobs and AddCollectionJobs for the read sides).</summary>
    public static IServiceCollection AddAgencyJobs(this IServiceCollection services)
    {
        services.AddScoped<AgencyDealSource>();
        services.AddScoped<IAgencyDealSource>(sp => sp.GetRequiredService<AgencyDealSource>());
        services.AddScoped<CommissionEngine>();
        services.AddScoped<CommissionRecognition>();
        services.AddScheduledJob<CommissionRecalcJob>(CommissionRecalcJob.JobId, "7 * * * *",
            "Tính lại hoa hồng đại lý theo chính sách đã duyệt, rồi lập sự kiện phân bổ hoa hồng treo của căn đã bàn giao / giao dịch đã hủy (mỗi giờ; lũy đẳng; " +
            "không chi tiền, không ghi sổ)");
        return services;
    }
}
