using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Project;

internal sealed class ProjectDirectory(IDbSession db) : RepositoryBase(db), IProjectDirectory
{
    public Task<ProjectInfo?> GetProjectAsync(long projectId, CancellationToken ct = default) =>
        FirstAsync<ProjectInfo>("""
            SELECT Id, LegalEntityId, ProjectCode, ProjectName, ProjectType, Status FROM prj.Project WHERE Id = @projectId AND IsDeleted = 0;
            """, new { projectId });

    public Task<SubdivisionInfo?> GetSubdivisionAsync(long subdivisionId, CancellationToken ct = default) =>
        FirstAsync<SubdivisionInfo>("""
            SELECT s.Id, s.ProjectId, s.LegalEntityId, s.SubdivisionCode, s.SubdivisionName, s.SalesGateLevel, s.Status
            FROM prj.Subdivision s JOIN prj.Project p ON p.Id = s.ProjectId AND p.IsDeleted = 0
            WHERE s.Id = @subdivisionId AND s.IsDeleted = 0;
            """, new { subdivisionId });

    public async Task<IReadOnlyList<SubdivisionInfo>> ListSubdivisionsAsync(long projectId, CancellationToken ct = default) =>
        (await QueryAsync<SubdivisionInfo>("""
            SELECT Id, ProjectId, LegalEntityId, SubdivisionCode, SubdivisionName, SalesGateLevel, Status
            FROM prj.Subdivision WHERE ProjectId = @projectId AND IsDeleted = 0 ORDER BY SortOrder, SubdivisionCode;
            """, new { projectId })).ToList();

    public Task<long?> GetPhaseProjectIdAsync(long phaseId, CancellationToken ct = default) =>
        FirstAsync<long?>("SELECT ProjectId FROM prj.ProjectPhase WHERE Id = @phaseId AND IsDeleted = 0;", new { phaseId });
}

/// <summary>M04 – registration (01 §3.1).</summary>
public static class ProjectModule
{
    public const string Code = "M04";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(ProjectPermissions.View, Code, "Xem dự án, giai đoạn, phân khu"),
        new(ProjectPermissions.Create, Code, "Tạo dự án", PermissionRisk.Sensitive),
        new(ProjectPermissions.Update, Code, "Sửa hồ sơ dự án, xóa mềm dự án chưa có sản phẩm"),
        new(ProjectPermissions.StatusChange, Code, "Đổi trạng thái dự án (SELLING, SUSPENDED…)", PermissionRisk.Sensitive),
        new(ProjectPermissions.StructureManage, Code, "Giai đoạn, cây phân khu – không gồm cổng mở bán"),
        new(ProjectPermissions.MemberManage, Code, "Thành viên dự án (ảnh hưởng phạm vi assignedProjects)", PermissionRisk.Sensitive),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
    }

    public static IServiceCollection AddProjectModule(this IServiceCollection services)
    {
        services.AddScoped<IProjectAccess, ProjectAccessResolver>();
        services.AddScoped<IProjectDirectory, ProjectDirectory>();
        services.AddScoped<ProjectService>();
        return services;
    }
}
