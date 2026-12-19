using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Reporting.Contracts;
using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Reporting;

/// <summary>M01 – registration (ADR-025): the executive dashboard over the rpt views (07).</summary>
public static class ReportingModule
{
    public const string Code = "M01";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(ReportingPermissions.DashboardView, Code, "Xem bảng điều hành (mỗi chỉ tiêu cần thêm quyền xem nguồn dữ liệu của nó)"),
        // M19 Report Studio slice 1 (ADR-073): every dataset also needs the permission of its source.
        new(ReportingPermissions.ReportView, "M19", "Báo cáo tự thiết kế: chạy truy vấn, xem báo cáo đã lưu / được chia sẻ (mỗi bộ dữ liệu cần thêm quyền nguồn)"),
        new(ReportingPermissions.ReportManage, "M19", "Báo cáo tự thiết kế: lưu, sửa, xóa báo cáo của mình", HumanOnly: true),
        new(ReportingPermissions.ReportExport, "M19", "Xuất báo cáo tự thiết kế ra CSV / Excel và đặt lịch gửi định kỳ (có ghi nhật ký)", PermissionRisk.Sensitive, HumanOnly: true),
        // ADR-102: plans / targets, versioned and approved through workflow TARGET_PLAN.
        new(ReportingPermissions.TargetView, "M19", "Xem kế hoạch chỉ tiêu và so sánh thực tế với kế hoạch", PermissionRisk.Sensitive),
        new(ReportingPermissions.TargetManage, "M19", "Lập, nhập Excel, trình, hủy kế hoạch chỉ tiêu và tạo phiên bản mới", PermissionRisk.Sensitive, HumanOnly: true),
        new(ReportingPermissions.TargetApprove, "M19", "Duyệt kế hoạch chỉ tiêu (không phải người lập)", PermissionRisk.Critical, HumanOnly: true),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        registry.AddWorkflowDocumentType(Targets.TargetWorkflowHandler.Registration);
    }

    public static IServiceCollection AddReportingModule(this IServiceCollection services)
    {
        services.AddScoped<DashboardService>();
        services.AddScoped<CashFlowService>();
        services.AddScoped<StudioService>();
        services.AddScoped<DynamicDashboardService>();   // ADR-077
        services.AddScoped<ReportScheduleService>();
        services.AddScoped<ReportDeliverer>();
        services.AddScoped<ReportScheduleJob>();
        services.AddScoped<IAiTool, DashboardKpisTool>();
        services.AddScoped<Targets.TargetComparer>();   // ADR-102
        services.AddScoped<Targets.TargetService>();
        services.AddScoped<Targets.TargetAchievementService>();
        services.AddScoped<IWorkflowDocumentHandler, Targets.TargetWorkflowHandler>();
        return services;
    }

    /// <summary>API host: scheduled report delivery (ADR-078) every 5 minutes; ReportSchedules:Enabled=false turns it off (test harness).</summary>
    public static IServiceCollection AddReportScheduleDelivery(this IServiceCollection services, bool enabled)
    {
        if (enabled) services.AddHostedService<ReportScheduleHostedService>();
        return services;
    }
}
