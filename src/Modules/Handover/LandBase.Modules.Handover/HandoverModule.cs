using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Handover.Contracts;
using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Handover;

/// <summary>M21 – registration (01 §3.1, ADR-022, ADR-023). Permissions as 05 §7 hdo.*; HDO_FINANCIAL_CONDITIONS has no default (BQ-53).</summary>
public static class HandoverModule
{
    public const string Code = "M21";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(HandoverPermissions.PlanView, Code, "Xem kế hoạch bàn giao, căn bàn giao, kết quả kiểm tra, biên bản"),
        new(HandoverPermissions.PlanManage, Code, "Lập, trình, hủy kế hoạch bàn giao; thêm căn đã ký hợp đồng vào kế hoạch đã duyệt", PermissionRisk.Sensitive),
        new(HandoverPermissions.PlanApprove, Code, "Duyệt kế hoạch bàn giao", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(HandoverPermissions.EligibilityPrepare, Code, "Lập kiểm tra đủ điều kiện bàn giao (ghi nhận yêu cầu nhập tay)", PermissionRisk.Sensitive),
        new(HandoverPermissions.EligibilityConfirm, Code, "Xác nhận kiểm tra đủ điều kiện bàn giao (không phải người lập)", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
        new(HandoverPermissions.AppointmentManage, Code, "Mời đăng ký, hẹn lịch, ghi nhận thông báo, hoãn, hủy lịch bàn giao", PermissionRisk.Sensitive),
        new(HandoverPermissions.InspectionPerform, Code, "Kiểm tra hiện trạng cùng khách hàng, ghi nhận khách từ chối nhận", PermissionRisk.Sensitive),
        new(HandoverPermissions.MinutesSign, Code, "Ghi nhận / hủy biên bản bàn giao đã ký", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(HandoverPermissions.HandoverComplete, Code, "Hoàn tất bàn giao (không phải người ghi nhận biên bản)", PermissionRisk.Critical, RequiresStepUp: true,
            HumanOnly: true),
        new(HandoverPermissions.DefectView, Code, "Xem lỗi / tồn tại bàn giao của các căn trong phạm vi"),
        new(HandoverPermissions.DefectManage, Code, "Ghi nhận, phân công, xử lý, sửa lỗi (kèm ảnh sau sửa), tạm hoãn lỗi", PermissionRisk.Sensitive),
        new(HandoverPermissions.DefectVerify, Code, "Nghiệm thu lỗi đã sửa (không phải người sửa), đóng lỗi khi khách xác nhận, hủy lỗi ghi nhầm (không phải người ghi)",
            PermissionRisk.Sensitive, HumanOnly: true),
        new(HandoverPermissions.ConfigManage, Code, "Danh mục loại lỗi và mẫu checklist kiểm tra hiện trạng", PermissionRisk.Sensitive),
    ];

    public static IEnumerable<BusinessRuleDefinition> RuleDefinitions() =>
    [
        new(HandoverRules.FinancialConditions, "HANDOVER", "Điều kiện tài chính để bàn giao",
            "Khoản nào phải thu đủ trước bàn giao: các đợt đến hạn tại ngày tham chiếu, các loại khoản / đợt theo sự kiện bắt buộc, dung sai. " +
            "Không mặc định thanh toán 100%. Chưa cấu hình thì yêu cầu tài chính là NOT_CHECKED và căn không đủ điều kiện (BQ-53).",
            FinancialConditions.Schema, "LEGAL_ENTITY,PROJECT", Code, BlockingWhenMissing: false),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        foreach (var r in RuleDefinitions()) registry.AddRuleDefinition(r);
        registry.AddWorkflowDocumentType(PlanWorkflowHandler.Registration);
    }

    public static IServiceCollection AddHandoverModule(this IServiceCollection services)
    {
        services.AddScoped<IAutomationTriggerSource, HandoverAutomationTriggers>();   // ADR-081 automation triggers
        services.AddScoped<IDocumentMergeSource, HandoverDocumentSources>();   // ADR-085 document generation
        services.AddScoped<IMessageAutomationRunner, HandoverAppointmentAutomation>();
        services.AddScoped<PlanService>();
        services.AddScoped<RequirementEvaluator>();
        services.AddScoped<HandoverService>();
        services.AddScoped<CustomerPortalHandover>();
        services.AddScoped<ConfigService>();
        services.AddScoped<DefectService>();
        services.AddScoped<IAiTool, HandoverItemListTool>();
        services.AddScoped<IAiTool, DefectListTool>();
        services.AddScoped<IAiContextEntityResolver, HandoverItemContextResolver>();
        services.AddScoped<IAiContextEntityResolver, HandoverPlanContextResolver>();
        services.AddScoped<InspectionService>();
        services.AddScoped<IWorkflowDocumentHandler, PlanWorkflowHandler>();
        return services;
    }
}
