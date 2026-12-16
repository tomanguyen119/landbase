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
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        foreach (var r in RuleDefinitions()) registry.AddRuleDefinition(r);
        registry.AddWorkflowDocumentType(PriceListWorkflowHandler.Registration);
    }

    public static IServiceCollection AddPropertyModule(this IServiceCollection services)
    {
        services.AddScoped<IPropertyStatusService, PropertyStatusService>();
        services.AddScoped<IProjectDeletionGuard, ProjectHasPropertiesGuard>();
        services.AddScoped<PropertyService>();
        services.AddScoped<PriceListService>();
        services.AddScoped<PriceListActivator>();
        services.AddScoped<IWorkflowDocumentHandler, PriceListWorkflowHandler>();
        return services;
    }

    /// <summary>Worker only: the price activation job and what it needs (no user-facing service).</summary>
    public static IServiceCollection AddPropertyJobs(this IServiceCollection services)
    {
        services.AddScoped<IPropertyStatusService, PropertyStatusService>();
        services.AddScoped<PriceListActivator>();
        services.AddScheduledJob<PriceActivationJob>(PriceActivationJob.JobId, "*/5 * * * *",
            "Kích hoạt bảng giá đã duyệt khi đến thời điểm hiệu lực (căn chưa mở bán → sẵn sàng mở bán)");
        return services;
    }
}
