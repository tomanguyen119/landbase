using System.Text.Json;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Project;

public sealed record StageTemplateCheck(string? Code, string? Name, bool? IsRequired, bool? RequiresEvidence);
public sealed record StageTemplateRequest(string? ProjectType, string? StageCode, string? StageName, int? SortOrder, bool? RequiresSecondApproval,
    bool? IsActive, IReadOnlyList<StageTemplateCheck>? Checks, string? RowVersion = null);

public sealed record StageTemplateCheckDto(string Code, string Name, bool IsRequired, bool RequiresEvidence);
/// <param name="Id">null: a stage of the standard template (the tenant has not customised this project type).</param>
public sealed record StageTemplateStageDto(long? Id, string StageCode, string StageName, int SortOrder, bool RequiresSecondApproval, bool IsActive,
    IReadOnlyList<StageTemplateCheckDto> Checks, string? RowVersion);
public sealed record StageTemplateDto(string ProjectType, bool Customized, IReadOnlyList<StageTemplateStageDto> Stages);

/// <summary>
/// LD-041: lifecycle stage templates per project type as tenant-editable data (layer 2). Until a tenant customises a project type, the standard
/// template in code (<see cref="LifecycleTemplate.For"/>) applies; "customise" copies it into prj.StageTemplate, where stages are renamed,
/// re-ordered, deactivated, added, their checklist edited and the per-stage flag RequiresSecondApproval set. A template only shapes the stages
/// created when a project's lifecycle is initialised – stages already created keep their own flag. Templates are never deleted (deactivate).
/// Permissions: prj.project.view to read, prj.lifecycle.manage to change; every change is audited (entity prj.StageTemplate).
/// </summary>
public sealed class StageTemplateService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IAuditLog audit) : RepositoryBase(db)
{
    public const string Entity = "prj.StageTemplate";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Row(long Id, string ProjectType, string StageCode, string StageName, int SortOrder, bool RequiresSecondApproval, bool IsActive,
        string? ChecksJson, byte[] RowVersion)
    {
        public StageTemplateStageDto ToDto() => new(Id, StageCode, StageName, SortOrder, RequiresSecondApproval, IsActive, ParseChecks(ChecksJson),
            Convert.ToBase64String(RowVersion));
    }

    private const string Columns = "Id, ProjectType, StageCode, StageName, SortOrder, RequiresSecondApproval, IsActive, ChecksJson, RowVersion";

    public async Task<StageTemplateDto> GetAsync(string? projectType, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.View);
        var type = Type(projectType);
        var rows = await RowsAsync(type);
        if (rows.Count > 0) return new StageTemplateDto(type, true, rows.Select(r => r.ToDto()).ToList());
        var order = 0;
        return new StageTemplateDto(type, false, LifecycleTemplate.For(type).Select(s => new StageTemplateStageDto(null, s.Code, s.Name, order += 10,
            s.RequiresSecondApproval, true, s.Checks.Select(c => new StageTemplateCheckDto(c.Code, c.Name, c.IsRequired, c.RequiresEvidence)).ToList(), null)).ToList());
    }

    /// <summary>Copies the standard template of the project type into the tenant's data (PRJ_TEMPLATE_EXISTS when already customised).</summary>
    public async Task<StageTemplateDto> CustomizeAsync(string? projectType, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.LifecycleManage);
        var type = Type(projectType);
        await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM prj.StageTemplate WITH (UPDLOCK, HOLDLOCK) WHERE ProjectType = @type;", new { type }) > 0)
                throw new ConflictException("Loại dự án này đã có mẫu riêng của doanh nghiệp.", "PRJ_TEMPLATE_EXISTS");
            await CopyStandardAsync(type);
            await audit.WriteAsync("CUSTOMIZE", Entity, null, after: new { type, source = LifecycleTemplate.Version }, ct: ct);
        }, ct: ct);
        return await GetAsync(type, ct);
    }

    /// <summary>Adds (id null) or changes a stage of the tenant's template; the first change of a project type copies the standard template first.</summary>
    public async Task<StageTemplateStageDto> SaveAsync(long? id, StageTemplateRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.LifecycleManage);
        var name = ProjectCatalog.Text(r.StageName, "stageName", 255);
        var checks = Checks(r.Checks);
        var checksJson = checks.Count == 0 ? null : JsonSerializer.Serialize(checks, Json);
        return await Db.InTransactionAsync(async () =>
        {
            long rowId;
            if (id is null)
            {
                var type = Type(r.ProjectType);
                var code = ProjectCatalog.Code(r.StageCode, "stageCode");
                if (await ScalarAsync<int>("SELECT COUNT(*) FROM prj.StageTemplate WITH (UPDLOCK, HOLDLOCK) WHERE ProjectType = @type;", new { type }) == 0)
                    await CopyStandardAsync(type);
                var order = r.SortOrder ?? (await ScalarAsync<int?>("SELECT MAX(SortOrder) FROM prj.StageTemplate WHERE ProjectType = @type;", new { type }) ?? 0) + 10;
                try
                {
                    rowId = await InsertAsync(type, code, name, order, r.RequiresSecondApproval ?? false, r.IsActive ?? true, checksJson);
                }
                catch (SqlException e) when (ProjectCatalog.IsUniqueViolation(e))
                {
                    throw new ConflictException($"Mã giai đoạn '{code}' đã có trong mẫu.", "PRJ_CODE_DUPLICATE");
                }
                await audit.WriteAsync("CREATE", Entity, rowId, after: new { type, code, name, order, r.RequiresSecondApproval }, ct: ct);
            }
            else
            {
                rowId = id.Value;
                var rowVersion = ProjectCatalog.RowVersion(r.RowVersion);
                var before = await FirstAsync<Row>($"SELECT {Columns} FROM prj.StageTemplate WHERE Id = @rowId AND IsDeleted = 0;", new { rowId })
                    ?? throw new NotFoundException("Giai đoạn mẫu", rowId);
                var flag = r.RequiresSecondApproval ?? before.RequiresSecondApproval;
                var active = r.IsActive ?? before.IsActive;
                var json = r.Checks is null ? before.ChecksJson : checksJson;
                if (await ExecAsync("""
                        UPDATE prj.StageTemplate SET StageName = @name, SortOrder = @order, RequiresSecondApproval = @flag, IsActive = @active, ChecksJson = @json,
                            UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @rowId AND IsDeleted = 0 AND RowVersion = @rowVersion;
                        """, new { name, order = r.SortOrder ?? before.SortOrder, flag, active, json, me.UserId, rowId, rowVersion }) == 0)
                    throw new ConcurrencyConflictException();
                // Turning the second approval off is audited explicitly: it weakens a four-eyes control for future projects.
                await audit.WriteAsync(before.RequiresSecondApproval && !flag ? "SECOND_APPROVAL_OFF" : "UPDATE", Entity, rowId,
                    before: new { before.StageName, before.SortOrder, before.RequiresSecondApproval, before.IsActive, before.ChecksJson },
                    after: new { StageName = name, r.SortOrder, RequiresSecondApproval = flag, IsActive = active, ChecksJson = json }, ct: ct);
            }
            return (await FirstAsync<Row>($"SELECT {Columns} FROM prj.StageTemplate WHERE Id = @rowId;", new { rowId }))!.ToDto();
        }, ct: ct);
    }

    /// <summary>The stages a new lifecycle of the project type gets: the tenant's active template stages, else the standard template.</summary>
    internal async Task<(string Source, IReadOnlyList<LifecycleTemplate.Stage> Stages)> ResolveAsync(string projectType)
    {
        var rows = await RowsAsync(projectType);
        if (rows.Count == 0) return (LifecycleTemplate.Version, LifecycleTemplate.For(projectType));
        return ("TENANT", rows.Where(r => r.IsActive).Select(r => new LifecycleTemplate.Stage(r.StageCode, r.StageName,
            ParseChecks(r.ChecksJson).Select(c => new LifecycleTemplate.Check(c.Code, c.Name, c.RequiresEvidence, c.IsRequired)).ToList(),
            r.RequiresSecondApproval)).ToList());
    }

    private async Task<List<Row>> RowsAsync(string type) =>
        (await QueryAsync<Row>($"SELECT {Columns} FROM prj.StageTemplate WHERE ProjectType = @type AND IsDeleted = 0 ORDER BY SortOrder, Id;", new { type })).ToList();

    private async Task CopyStandardAsync(string type)
    {
        var order = 0;
        foreach (var s in LifecycleTemplate.For(type))
            await InsertAsync(type, s.Code, s.Name, order += 10, s.RequiresSecondApproval, true, JsonSerializer.Serialize(
                s.Checks.Select(c => new StageTemplateCheckDto(c.Code, c.Name, c.IsRequired, c.RequiresEvidence)).ToList(), Json));
    }

    private Task<long> InsertAsync(string type, string code, string name, int order, bool flag, bool active, string? checksJson) =>
        ScalarAsync<long>("""
            INSERT prj.StageTemplate (TenantId, ProjectType, StageCode, StageName, SortOrder, RequiresSecondApproval, IsActive, ChecksJson, CreatedBy)
            VALUES (@TenantId, @type, @code, @name, @order, @flag, @active, @checksJson, @UserId);
            SELECT CAST(SCOPE_IDENTITY() AS bigint);
            """, new { me.TenantId, type, code, name, order, flag, active, checksJson, me.UserId });

    private static string Type(string? value)
    {
        var t = (value ?? "").Trim().ToUpperInvariant();
        return ProjectCatalog.Types.Contains(t) ? t : throw ValidationException.For("projectType", "Loại dự án không hợp lệ.");
    }

    private static List<StageTemplateCheckDto> Checks(IReadOnlyList<StageTemplateCheck>? checks)
    {
        var list = new List<StageTemplateCheckDto>();
        foreach (var c in checks ?? [])
        {
            var code = ProjectCatalog.Code(c.Code, "checks.code");
            if (list.Any(x => x.Code == code)) throw ValidationException.For("checks.code", $"Mã mục kiểm tra '{code}' bị trùng.");
            list.Add(new StageTemplateCheckDto(code, ProjectCatalog.Text(c.Name, "checks.name", 300), c.IsRequired ?? true, c.RequiresEvidence ?? false));
        }
        if (list.Count > 50) throw ValidationException.For("checks", "Tối đa 50 mục kiểm tra.");
        return list;
    }

    private static IReadOnlyList<StageTemplateCheckDto> ParseChecks(string? json) =>
        string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<StageTemplateCheckDto>>(json, Json) ?? [];
}

/// <summary>
/// LD-041 four eyes: closing a stage whose template requires a second approval (workflow PROJECT_STAGE_CLOSE). Approved → COMPLETED with the approver
/// as CompletedBy – never the requester (the engine excludes the submitter, this handler and the table CHECK refuse it again); rejected / returned /
/// withdrawn → back to IN_PROGRESS.
/// </summary>
public sealed class StageCloseWorkflowHandler(IDbSession db, IAuditLog audit, IClock clock) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string Type = "PROJECT_STAGE_CLOSE";
    public const string Standard = "STANDARD";

    public static WorkflowDocumentType Registration => new(Type, "Duyệt đóng giai đoạn vòng đời dự án", ProjectModule.Code, ProjectPermissions.LifecycleApprove, [Standard]);

    public string DocumentType => Type;

    private sealed record Pending(long Id, long LegalEntityId, string StageCode, long CloseRequestedBy);

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var s = await LoadAsync(o.DocumentId);
        var self = WorkflowSelfApproval.Check(o, "Người đề nghị không tự duyệt đóng giai đoạn.", s.CloseRequestedBy);   // ADR-129
        try
        {
            await ExecAsync("""
                UPDATE prj.ProjectStage SET Status = 'COMPLETED', ActualEnd = @today, CompletedBy = @ActorUserId, SelfApproved = @self, CompletedAt = SYSUTCDATETIME(),
                    UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
                WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
                """, new { today = clock.BusinessToday, o.ActorUserId, self, s.Id });
        }
        catch (SqlException e) when (e.Number == 51660)
        {
            throw new BusinessRuleException("PRJ_STAGE_GATE_OPEN", "Còn mục kiểm tra bắt buộc chưa xong.");
        }
        await audit.WriteAsync("COMPLETE", ProjectLifecycleService.StageEntity, s.Id, before: new { Status = "PENDING_APPROVAL" },
            after: new { s.StageCode, Status = "COMPLETED", approvedBy = o.ActorUserId, o.Comment, WorkflowInstanceId = o.InstanceId }, legalEntityId: s.LegalEntityId, ct: ct);
    }

    public Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => BackAsync(o, "COMPLETE_REJECTED", ct);
    public Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => BackAsync(o, "COMPLETE_RETURNED", ct);
    public Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => BackAsync(o, "COMPLETE_WITHDRAWN", ct);

    private async Task BackAsync(WorkflowOutcome o, string action, CancellationToken ct)
    {
        var s = await LoadAsync(o.DocumentId);
        await ExecAsync("""
            UPDATE prj.ProjectStage SET Status = 'IN_PROGRESS', CloseRequestedBy = NULL, CloseRequestedAt = NULL, StatusReason = @Comment,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { Comment = o.Comment is { Length: > 1000 } c ? c[..1000] : o.Comment, o.ActorUserId, s.Id });
        await audit.WriteAsync(action, ProjectLifecycleService.StageEntity, s.Id, before: new { Status = "PENDING_APPROVAL" },
            after: new { s.StageCode, Status = "IN_PROGRESS", o.Comment, WorkflowInstanceId = o.InstanceId }, legalEntityId: s.LegalEntityId, ct: ct);
    }

    private async Task<Pending> LoadAsync(long id) =>
        await FirstAsync<Pending>("""
            SELECT Id, LegalEntityId, StageCode, CloseRequestedBy FROM prj.ProjectStage WITH (UPDLOCK, ROWLOCK)
            WHERE Id = @id AND IsDeleted = 0 AND Status = 'PENDING_APPROVAL';
            """, new { id })
        ?? throw new BusinessRuleException("INVALID_TRANSITION", "Giai đoạn không chờ duyệt đóng.");
}
