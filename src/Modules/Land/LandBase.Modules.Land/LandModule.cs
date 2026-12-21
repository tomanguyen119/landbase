using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Land.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Land;

/// <summary>
/// A02 / ADR-113: a project that land parcels or live investment cases point to is not soft-deleted – otherwise the parcel / case keeps a link to a
/// deleted project and can no longer be saved (LAND_PROJECT_INVALID / IVM_PROJECT_INVALID). Cancelled cases do not block.
/// </summary>
internal sealed class ProjectHasLandRecordsGuard(IDbSession db) : RepositoryBase(db), IProjectDeletionGuard
{
    public async Task<(string Code, string Message)?> BlockAsync(long projectId, CancellationToken ct = default)
    {
        var (parcels, cases) = await FirstAsync<(int, int)>("""
            SELECT (SELECT COUNT(*) FROM land.Parcel WHERE ProjectId = @projectId AND IsDeleted = 0),
                   (SELECT COUNT(*) FROM ivm.InvestmentCase WHERE ProjectId = @projectId AND IsDeleted = 0 AND Status <> 'CANCELLED');
            """, new { projectId });
        if (parcels > 0) return ("PRJ_HAS_PARCELS", $"Dự án đang gắn với {parcels} thửa đất trong sổ quỹ đất; gỡ liên kết trước khi xóa.");
        if (cases > 0) return ("PRJ_HAS_INVESTMENT_CASES", $"Dự án đang gắn với {cases} phương án đầu tư còn hiệu lực; hủy phương án chưa duyệt, hoặc chuyển dự án sang Đã hủy thay vì xóa.");
        return null;
    }
}

/// <summary>M03 – registration (01 §3.1, ADR-035). Permissions as 05 §7 land.* / ivm.*.</summary>
public static class LandModule
{
    public const string Code = "M03";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(LandPermissions.ParcelView, Code, "Xem sổ thửa đất"),
        new(LandPermissions.ParcelManage, Code, "Thêm / sửa thông tin thửa đất", PermissionRisk.Sensitive),
        new(LandPermissions.ParcelVerify, Code, "Xác minh pháp lý thửa đất với giấy tờ gốc / đánh dấu tranh chấp (không phải người nhập)", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
        new(LandPermissions.CaseView, Code, "Xem phương án đầu tư", PermissionRisk.Sensitive),
        new(LandPermissions.CaseManage, Code, "Lập, trình, hủy phương án đầu tư", PermissionRisk.Sensitive),
        new(LandPermissions.CaseApprove, Code, "Duyệt phương án đầu tư (không phải người lập)", PermissionRisk.Critical, HumanOnly: true),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        registry.AddWorkflowDocumentType(CaseWorkflowHandler.Registration);
    }

    public static IServiceCollection AddLandModule(this IServiceCollection services)
    {
        services.AddScoped<ParcelService>();
        services.AddScoped<IProjectDeletionGuard, ProjectHasLandRecordsGuard>();   // A02 / ADR-113
        services.AddScoped<IAiTool, ParcelListTool>();
        services.AddScoped<IAiTool, InvestmentCaseListTool>();
        services.AddScoped<IAiContextEntityResolver, InvestmentCaseContextResolver>();
        services.AddScoped<IAiContextEntityResolver, ParcelContextResolver>();
        services.AddScoped<InvestmentService>();
        services.AddScoped<Analytics.InvestmentAnalyticsService>();   // ADR-102
        services.AddScoped<IAiTool, CaseAnalyticsTool>();
        services.AddScoped<IWorkflowDocumentHandler, CaseWorkflowHandler>();
        return services;
    }
}
