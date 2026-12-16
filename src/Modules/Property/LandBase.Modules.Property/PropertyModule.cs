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
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
    }

    public static IServiceCollection AddPropertyModule(this IServiceCollection services)
    {
        services.AddScoped<IPropertyStatusService, PropertyStatusService>();
        services.AddScoped<IProjectDeletionGuard, ProjectHasPropertiesGuard>();
        services.AddScoped<PropertyService>();
        return services;
    }
}
