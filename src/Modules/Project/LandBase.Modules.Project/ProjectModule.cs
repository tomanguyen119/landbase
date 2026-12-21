using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Project;

internal sealed class ProjectDirectory(IDbSession db) : RepositoryBase(db), IProjectDirectory
{
    public Task<ProjectInfo?> GetProjectAsync(long projectId, CancellationToken ct = default) =>
        FirstAsync<ProjectInfo>("""
            SELECT Id, LegalEntityId, ProjectCode, ProjectName, ProjectType, Status FROM prj.Project WHERE Id = @projectId AND IsDeleted = 0;
            """, new { projectId });

    public Task<ProjectInfo?> FindProjectByCodeAsync(long legalEntityId, string projectCode, CancellationToken ct = default) =>
        FirstAsync<ProjectInfo>("""
            SELECT Id, LegalEntityId, ProjectCode, ProjectName, ProjectType, Status FROM prj.Project
            WHERE LegalEntityId = @legalEntityId AND ProjectCode = @projectCode AND IsDeleted = 0;
            """, new { legalEntityId, projectCode });

    public async Task<IReadOnlyList<long>> ListProjectIdsAsync(IReadOnlyCollection<long> legalEntityIds, CancellationToken ct = default) =>
        (await QueryAsync<long>("SELECT Id FROM prj.Project WHERE LegalEntityId IN @ids AND IsDeleted = 0;",
            new { ids = legalEntityIds.DefaultIfEmpty(-1).ToArray() })).ToList();

    public Task<SubdivisionInfo?> GetSubdivisionAsync(long subdivisionId, CancellationToken ct = default) =>
        FirstAsync<SubdivisionInfo>("""
            SELECT s.Id, s.ProjectId, s.LegalEntityId, s.SubdivisionCode, s.SubdivisionName, s.SalesGateLevel, s.Status, s.ParentSubdivisionId
            FROM prj.Subdivision s JOIN prj.Project p ON p.Id = s.ProjectId AND p.IsDeleted = 0
            WHERE s.Id = @subdivisionId AND s.IsDeleted = 0;
            """, new { subdivisionId });

    public async Task<IReadOnlyList<SubdivisionInfo>> ListSubdivisionsAsync(long projectId, CancellationToken ct = default) =>
        (await QueryAsync<SubdivisionInfo>("""
            SELECT Id, ProjectId, LegalEntityId, SubdivisionCode, SubdivisionName, SalesGateLevel, Status, ParentSubdivisionId
            FROM prj.Subdivision WHERE ProjectId = @projectId AND IsDeleted = 0 ORDER BY SortOrder, SubdivisionCode;
            """, new { projectId })).ToList();

    public async Task<IReadOnlyDictionary<long, SubdivisionLayout>> ListSubdivisionLayoutsAsync(long projectId, CancellationToken ct = default) =>
        (await QueryAsync<(long Id, string LayoutJson)>("""
            SELECT Id, LayoutJson FROM prj.Subdivision WHERE ProjectId = @projectId AND IsDeleted = 0 AND LayoutJson IS NOT NULL;
            """, new { projectId }))
        .Select(x => (x.Id, Layout: SubdivisionLayouts.Parse(x.LayoutJson)))
        .Where(x => x.Layout is not null).ToDictionary(x => x.Id, x => x.Layout!);

    public Task<long?> GetPhaseProjectIdAsync(long phaseId, CancellationToken ct = default) =>
        FirstAsync<long?>("SELECT ProjectId FROM prj.ProjectPhase WHERE Id = @phaseId AND IsDeleted = 0;", new { phaseId });

    public Task<string?> GetPhaseCodeAsync(long phaseId, CancellationToken ct = default) =>
        FirstAsync<string?>("SELECT PhaseCode FROM prj.ProjectPhase WHERE Id = @phaseId AND IsDeleted = 0;", new { phaseId });
}

/// <summary>
/// The sales-gate write path (02 §4). M05 calls it while approving a sales-gate decision, inside the engine's transaction; the procedure
/// re-checks the level the decision was made from, so two approvals can never both apply.
/// </summary>
internal sealed class SubdivisionSalesGateWriter(IDbSession db, IDataContextAccessor ctx, IOutbox outbox, IAuditLog audit, IClock clock)
    : RepositoryBase(db), ISubdivisionSalesGateWriter
{
    public async Task SetAsync(long subdivisionId, string fromLevel, string toLevel, long decisionId, long approvedBy, CancellationToken ct = default)
    {
        if (Db.Transaction is null)
            throw new InvalidOperationException("The sales gate changes inside the approval's transaction (IDbSession.InTransactionAsync).");
        var s = await FirstAsync<SubdivisionInfo>("""
            SELECT Id, ProjectId, LegalEntityId, SubdivisionCode, SubdivisionName, SalesGateLevel, Status, ParentSubdivisionId
            FROM prj.Subdivision WITH (UPDLOCK, ROWLOCK) WHERE Id = @subdivisionId AND IsDeleted = 0;
            """, new { subdivisionId }) ?? throw new NotFoundException("Phân khu", subdivisionId);
        var at = clock.UtcNow;
        try
        {
            await ExecAsync("""
                EXEC prj.usp_SetSalesGateLevel @SubdivisionId = @subdivisionId, @FromLevel = @fromLevel, @ToLevel = @toLevel, @UserId = @approvedBy, @At = @at;
                """, new { subdivisionId, fromLevel, toLevel, approvedBy, at });
        }
        catch (SqlException e) when (e.Number == 51045)
        {
            throw new ConflictException("Cổng bán hàng của phân khu đã thay đổi kể từ khi trình quyết định.", "LGL_GATE_SNAPSHOT_STALE");
        }
        await audit.WriteAsync("SALES_GATE_CHANGE", "prj.Subdivision", subdivisionId, before: new { SalesGateLevel = fromLevel },
            after: new { SalesGateLevel = toLevel, decisionId }, legalEntityId: s.LegalEntityId, ct: ct);
        await outbox.EnqueueAsync(new SubdivisionSalesGateChanged(ctx.Current.TenantId!.Value, s.LegalEntityId, s.ProjectId, subdivisionId, fromLevel,
            toLevel, decisionId, approvedBy, at), ct);
    }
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
        new(ProjectPermissions.LifecycleManage, Code, "Vòng đời dự án: giai đoạn, danh mục kiểm tra cổng, mẫu giai đoạn theo loại dự án (ADR-113, LD-041)"),
        new(ProjectPermissions.LifecycleApprove, Code, "Duyệt đóng giai đoạn vòng đời cần người thứ hai (không phải người đề nghị, LD-041)", PermissionRisk.Critical,
            HumanOnly: true),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        registry.AddWorkflowDocumentType(StageCloseWorkflowHandler.Registration);   // LD-041 four eyes on closing a stage
        // ADR-113: optional tenant status machine; not configured → ProjectCatalog.StandardTransitions (never blocks).
        registry.AddRuleDefinition(new BusinessRuleDefinition(
            RuleCode: ProjectCatalog.TransitionsRule, Category: "PROPERTY", Name: "Các bước chuyển trạng thái dự án",
            Description: "Bước chuyển trạng thái dự án được phép theo mô hình doanh nghiệp: {\"transitions\": {\"PLANNING\": [\"PRE_DEVELOPMENT\", …]}}. " +
                         "Chưa cấu hình thì dùng máy trạng thái chuẩn (ADR-113, BQ-76). COMPLETED / CANCELLED luôn là trạng thái cuối.",
            ValueSchemaJson: ProjectCatalog.TransitionsSchema, AllowedScopes: "LEGAL_ENTITY,PROJECT", OwnerModule: Code, BlockingWhenMissing: false));
    }

    public static IServiceCollection AddProjectModule(this IServiceCollection services)
    {
        services.AddScoped<IProjectAccess, ProjectAccessResolver>();
        services.AddScoped<IProjectDirectory, ProjectDirectory>();
        // ADR-099 screen context
        services.AddScoped<IAiContextEntityResolver, ProjectContextResolver>();
        services.AddScoped<ProjectService>();
        services.AddScoped<ProjectLifecycleService>();   // ADR-113
        services.AddScoped<StageTemplateService>();      // LD-041 stage templates per project type
        services.AddScoped<IWorkflowDocumentHandler, StageCloseWorkflowHandler>();
        services.AddScoped<ICustomFieldEntityAccess, ProjectCustomFieldAccess>();
        services.AddScoped<ISubdivisionSalesGateWriter, SubdivisionSalesGateWriter>();
        services.AddScoped<IFormulaFieldSource, ProjectFormulaFields>();   // ADR-093 locality of the project for formula conditions
        return services;
    }

    /// <summary>Worker only: read-only project lookups for jobs of other modules.</summary>
    public static IServiceCollection AddProjectDirectory(this IServiceCollection services)
    {
        services.AddScoped<IProjectDirectory, ProjectDirectory>();
        return services;
    }
}
