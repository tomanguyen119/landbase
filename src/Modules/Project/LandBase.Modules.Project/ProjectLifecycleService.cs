using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Authorization;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Project;

public sealed record StageRequest(string? StageCode, string? StageName, int? SortOrder, DateOnly? PlannedStart, DateOnly? PlannedEnd, long? OwnerUserId,
    string? Note, string? RowVersion = null);
public sealed record StageTransitionRequest(string? Action, string? Reason, string? RowVersion);
public sealed record StageCheckRequest(string? CheckCode, string? CheckName, int? SortOrder, bool? IsRequired, bool? RequiresEvidence, string? RowVersion = null);
public sealed record StageCheckStatusRequest(string? Status, string? Note, long? EvidenceDocumentId, string? RowVersion);
/// <summary>LD-041: a correction of a closed stage – a new stage linked to it (the closed one is never reopened).</summary>
public sealed record StageAdjustmentRequest(string? Reason, string? StageName);

public sealed record StageCheckDto(long Id, long StageId, long ProjectId, string CheckCode, string CheckName, int SortOrder, bool IsRequired,
    bool RequiresEvidence, string Status, long? EvidenceDocumentId, long? DoneBy, DateTime? DoneAt, string? Note, string RowVersion);
public sealed record StageDto(long Id, long ProjectId, string StageCode, string StageName, int SortOrder, DateOnly? PlannedStart, DateOnly? PlannedEnd,
    DateOnly? ActualStart, DateOnly? ActualEnd, long? OwnerUserId, string Status, long? CompletedBy, DateTime? CompletedAt, string? StatusReason,
    string? Note, string RowVersion, bool RequiresSecondApproval = false, long? AdjustsStageId = null, long? CloseRequestedBy = null,
    DateTime? CloseRequestedAt = null)
{
    public IReadOnlyList<StageCheckDto> Checks { get; init; } = [];
    /// <summary>Required checks still PENDING – what blocks COMPLETE.</summary>
    public int OpenRequiredChecks => Checks.Count(c => c.IsRequired && c.Status == "PENDING");
}
/// <summary>The lifecycle of a project: its stages in order, the stage(s) in progress and the counts shown in the header.</summary>
public sealed record LifecycleDto(long ProjectId, string ProjectStatus, IReadOnlyList<StageDto> Stages, string? CurrentStageCode, int CompletedStages,
    int SkippedStages, int TotalStages);

/// <summary>
/// ADR-113 (audit A02): the project lifecycle as stages with a gate checklist – market research, land sourcing and due diligence, investment
/// analysis, investment policy approval, planning and design, land allocation, permits, total investment / budget, contractor selection,
/// construction, sales launch, acceptance, handover, warranty, settlement, closure. The template is a suggestion (no legal rule is derived from
/// it): the enterprise adds, renames, re-orders stages and checks, marks a check "not applicable" with a note, or skips a stage with a reason.
/// Server-enforced: NOT_STARTED → IN_PROGRESS → COMPLETED (no required check pending) | SKIPPED (reason). LD-041: a COMPLETED / SKIPPED stage is
/// never reopened (service and V179 trigger) – a mistake is corrected by an adjustment stage linked to it; a stage whose template sets
/// RequiresSecondApproval closes through PENDING_APPROVAL and the workflow PROJECT_STAGE_CLOSE, approved by someone other than the requester
/// (four eyes; it cannot be skipped). Checks of a closed or pending stage are locked; nothing changes once the project is COMPLETED / CANCELLED.
/// Stages are not forced into sequence – in practice they overlap (sales open during construction). Every change is audited (entity prj.ProjectStage).
/// The stages created for a project come from the tenant's stage template of its project type, or the standard one (LD-041, <see cref="StageTemplateService"/>).
/// </summary>
public sealed class ProjectLifecycleService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IUserDirectory users,
    IDocumentDirectory documents, IAuditLog audit, IClock clock, IWorkflowEngine workflow, StageTemplateService templates) : RepositoryBase(db)
{
    public const string StageEntity = "prj.ProjectStage";
    public const string CheckEntity = "prj.ProjectStageCheck";
    /// <summary>REOPEN is recognised only to answer PRJ_STAGE_CLOSED (LD-041); WITHDRAW takes back a close request waiting for approval.</summary>
    public static readonly IReadOnlySet<string> Actions = new HashSet<string>(StringComparer.Ordinal) { "START", "COMPLETE", "SKIP", "WITHDRAW", "REOPEN" };
    public static readonly IReadOnlySet<string> CheckStatuses = new HashSet<string>(StringComparer.Ordinal) { "PENDING", "DONE", "NOT_APPLICABLE" };

    private const string StageColumns = """
        Id, ProjectId, StageCode, StageName, SortOrder, PlannedStart, PlannedEnd, ActualStart, ActualEnd, OwnerUserId, Status, CompletedBy, CompletedAt,
        StatusReason, Note, RowVersion, RequiresSecondApproval, AdjustsStageId, CloseRequestedBy, CloseRequestedAt
        """;
    private const string CheckColumns = """
        Id, StageId, ProjectId, CheckCode, CheckName, SortOrder, IsRequired, RequiresEvidence, Status, EvidenceDocumentId, DoneBy, DoneAt, Note, RowVersion
        """;

    // ------------------------------------------------------------------ read

    public async Task<LifecycleDto> GetAsync(long projectId, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.View);
        var project = await LoadProjectAsync(projectId, ProjectPermissions.View, ct);
        return await LifecycleAsync(project);
    }

    // ------------------------------------------------------------------ template

    /// <summary>Creates the stages and checks of the stage template of the project's type (tenant's, else standard); only when the project has no
    /// stage yet (PRJ_LIFECYCLE_EXISTS).</summary>
    public async Task<LifecycleDto> InitializeAsync(long projectId, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.LifecycleManage);
        var project = await LoadWritableAsync(projectId, ct);
        var (source, template) = await templates.ResolveAsync(project.ProjectType);
        await Db.InTransactionAsync(async () =>
        {
            await ExecAsync("SELECT Id FROM prj.Project WITH (UPDLOCK, ROWLOCK) WHERE Id = @projectId;", new { projectId });
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM prj.ProjectStage WHERE ProjectId = @projectId AND IsDeleted = 0;", new { projectId }) > 0)
                throw new ConflictException("Dự án đã có vòng đời; thêm hoặc sửa từng giai đoạn.", "PRJ_LIFECYCLE_EXISTS");
            var order = 0;
            foreach (var stage in template)
            {
                order += 10;
                var stageId = await InsertStageAsync(project, stage.Code, stage.Name, order, null, null, null, null, stage.RequiresSecondApproval, null);
                var checkOrder = 0;
                foreach (var check in stage.Checks)
                    await InsertCheckAsync(project, stageId, check.Code, check.Name, checkOrder += 10, check.IsRequired, check.RequiresEvidence);
            }
            await audit.WriteAsync("LIFECYCLE_INIT", EntityName, projectId, after: new { template = source, project.ProjectType, stages = template.Count },
                legalEntityId: project.LegalEntityId, ct: ct);
        }, ct: ct);
        return await LifecycleAsync(project);
    }

    private const string EntityName = ProjectService.EntityName;

    // ------------------------------------------------------------------ stages

    public async Task<StageDto> SaveStageAsync(long projectId, long? stageId, StageRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.LifecycleManage);
        var project = await LoadWritableAsync(projectId, ct);
        var code = ProjectCatalog.Code(r.StageCode, "stageCode");
        var name = ProjectCatalog.Text(r.StageName, "stageName", 255);
        var note = ProjectCatalog.Optional(r.Note, "note", 2000);
        if (r.PlannedStart is { } s && r.PlannedEnd is { } e && e < s) throw ValidationException.For("plannedEnd", "Ngày kết thúc trước ngày bắt đầu.");
        if (r.OwnerUserId is { } owner)
        {
            var u = (await users.GetUsersAsync([owner], ct)).SingleOrDefault();
            if (u is not { IsActive: true, UserType: "INTERNAL" }) throw ValidationException.For("ownerUserId", "Người phụ trách phải là người dùng nội bộ đang hoạt động.");
        }
        return await Db.InTransactionAsync(async () =>
        {
            long id;
            try
            {
                if (stageId is null)
                {
                    var order = r.SortOrder ?? (await ScalarAsync<int?>("SELECT MAX(SortOrder) FROM prj.ProjectStage WHERE ProjectId = @projectId;", new { projectId }) ?? 0) + 10;
                    id = await InsertStageAsync(project, code, name, order, r.PlannedStart, r.PlannedEnd, r.OwnerUserId, note, false, null);
                    await audit.WriteAsync("CREATE", StageEntity, id, after: new { projectId, code, name, order }, legalEntityId: project.LegalEntityId, ct: ct);
                }
                else
                {
                    id = stageId.Value;
                    var rowVersion = ProjectCatalog.RowVersion(r.RowVersion);
                    var before = await StageAsync(projectId, id);
                    var n = await ExecAsync("""
                        UPDATE prj.ProjectStage SET StageCode = @code, StageName = @name, SortOrder = @SortOrder, PlannedStart = @PlannedStart, PlannedEnd = @PlannedEnd,
                            OwnerUserId = @OwnerUserId, Note = @note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @id AND ProjectId = @projectId AND IsDeleted = 0 AND RowVersion = @rowVersion;
                        """, new { code, name, SortOrder = r.SortOrder ?? before.SortOrder, r.PlannedStart, r.PlannedEnd, r.OwnerUserId, note, me.UserId, id, projectId, rowVersion });
                    if (n == 0) throw new ConcurrencyConflictException();
                    await audit.WriteAsync("UPDATE", StageEntity, id, before: Plain(before),
                        after: new { code, name, r.SortOrder, r.PlannedStart, r.PlannedEnd, r.OwnerUserId }, legalEntityId: project.LegalEntityId, ct: ct);
                }
            }
            catch (SqlException e) when (ProjectCatalog.IsUniqueViolation(e))
            {
                throw new ConflictException($"Mã giai đoạn vòng đời '{code}' đã có trong dự án.", "PRJ_CODE_DUPLICATE");
            }
            return await StageWithChecksAsync(projectId, id);
        }, ct: ct);
    }

    /// <summary>START | COMPLETE | SKIP | WITHDRAW (see the class summary). SKIP needs a reason; COMPLETE needs no required check pending and, for a
    /// stage that requires a second approval, only requests the close (PENDING_APPROVAL, workflow PROJECT_STAGE_CLOSE). REOPEN is refused (LD-041).</summary>
    public async Task<StageDto> TransitionAsync(long projectId, long stageId, StageTransitionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.LifecycleManage);
        var rowVersion = ProjectCatalog.RowVersion(r.RowVersion);
        var action = (r.Action ?? "").Trim().ToUpperInvariant();
        if (!Actions.Contains(action)) throw ValidationException.For("action", "Một trong: START, COMPLETE, SKIP, WITHDRAW.");
        if (action == "REOPEN")
            throw new BusinessRuleException("PRJ_STAGE_CLOSED", "Giai đoạn đã đóng không mở lại; lập giai đoạn điều chỉnh có liên kết nếu cần sửa sai sót.");
        var project = await LoadWritableAsync(projectId, ct);
        var reason = action is "SKIP" or "WITHDRAW" ? ProjectCatalog.Text(r.Reason, "reason", 1000) : ProjectCatalog.Optional(r.Reason, "reason", 1000);
        return await Db.InTransactionAsync(async () =>
        {
            var before = await FirstAsync<StageRow>($"SELECT {StageColumns} FROM prj.ProjectStage WITH (UPDLOCK, ROWLOCK) WHERE Id = @stageId AND ProjectId = @projectId AND IsDeleted = 0;",
                new { stageId, projectId }) ?? throw new NotFoundException("Giai đoạn vòng đời", stageId);
            if (before.Status is "COMPLETED" or "SKIPPED")
                throw new BusinessRuleException("PRJ_STAGE_CLOSED", "Giai đoạn đã đóng không thay đổi trạng thái; lập giai đoạn điều chỉnh nếu cần sửa sai sót.");
            var to = (action, before.Status) switch
            {
                ("START", "NOT_STARTED") => "IN_PROGRESS",
                ("COMPLETE", "IN_PROGRESS") => before.RequiresSecondApproval ? "PENDING_APPROVAL" : "COMPLETED",
                ("SKIP", "NOT_STARTED" or "IN_PROGRESS") when before.RequiresSecondApproval =>
                    throw new BusinessRuleException("PRJ_STAGE_SECOND_APPROVAL",
                        "Giai đoạn này cần người thứ hai duyệt khi đóng nên không bỏ qua được; đánh dấu các mục không áp dụng rồi đề nghị hoàn thành."),
                ("SKIP", "NOT_STARTED" or "IN_PROGRESS") => "SKIPPED",
                ("WITHDRAW", "PENDING_APPROVAL") => "IN_PROGRESS",
                _ => throw new BusinessRuleException("INVALID_TRANSITION", $"Không thể {ActionLabel(action)} giai đoạn đang ở trạng thái {before.Status}."),
            };
            if (action == "WITHDRAW") await workflow.WithdrawAsync(StageCloseWorkflowHandler.Type, stageId, reason!, ct);
            if (action == "COMPLETE")
            {
                var open = (await QueryAsync<string>("""
                    SELECT CheckName FROM prj.ProjectStageCheck WITH (UPDLOCK) WHERE StageId = @stageId AND IsRequired = 1 AND Status = 'PENDING' ORDER BY SortOrder, Id;
                    """, new { stageId })).ToList();
                if (open.Count > 0)
                    throw new BusinessRuleException("PRJ_STAGE_GATE_OPEN", $"Còn {open.Count} mục kiểm tra bắt buộc chưa xong: {string.Join("; ", open.Take(5))}.",
                        new Dictionary<string, string[]> { ["checks"] = open.ToArray() });
            }
            var today = clock.BusinessToday;
            int n;
            try
            {
                n = await ExecAsync("""
                    UPDATE prj.ProjectStage SET Status = @to,
                        ActualStart = CASE WHEN @to = 'IN_PROGRESS' AND ActualStart IS NULL THEN @today ELSE ActualStart END,
                        ActualEnd = CASE WHEN @to = 'COMPLETED' THEN @today WHEN @to = 'IN_PROGRESS' THEN NULL ELSE ActualEnd END,
                        CompletedBy = CASE WHEN @to = 'COMPLETED' THEN @UserId END, CompletedAt = CASE WHEN @to = 'COMPLETED' THEN SYSUTCDATETIME() END,
                        CloseRequestedBy = CASE WHEN @to = 'PENDING_APPROVAL' THEN @UserId END,
                        CloseRequestedAt = CASE WHEN @to = 'PENDING_APPROVAL' THEN SYSUTCDATETIME() END,
                        StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @stageId AND ProjectId = @projectId AND IsDeleted = 0 AND RowVersion = @rowVersion;
                    """, new { to, today, me.UserId, reason, stageId, projectId, rowVersion });
            }
            catch (SqlException e) when (e.Number == 51660)
            {
                throw new BusinessRuleException("PRJ_STAGE_GATE_OPEN", "Còn mục kiểm tra bắt buộc chưa xong.");
            }
            if (n == 0) throw new ConcurrencyConflictException();
            if (to == "PENDING_APPROVAL")
                await workflow.SubmitAsync(new WorkflowSubmission(StageCloseWorkflowHandler.Type, stageId, $"Đóng giai đoạn {before.StageName} – dự án {project.ProjectCode}",
                    before.StageCode, null, project.LegalEntityId, StageCloseWorkflowHandler.Standard, [me.UserId]), ct);
            await audit.WriteAsync(to == "PENDING_APPROVAL" ? "COMPLETE_REQUEST" : action, StageEntity, stageId, before: new { before.StageCode, before.Status },
                after: new { before.StageCode, Status = to, reason }, legalEntityId: project.LegalEntityId, ct: ct);
            return await StageWithChecksAsync(projectId, stageId);
        }, ct: ct);
    }

    private static string ActionLabel(string action) => action switch
    {
        "START" => "bắt đầu", "COMPLETE" => "hoàn thành", "SKIP" => "bỏ qua", "WITHDRAW" => "rút đề nghị đóng", _ => "mở lại",
    };

    /// <summary>LD-041: a COMPLETED / SKIPPED stage is corrected by a new stage linked to it (code STAGE_DCn, right after it, same checks pending,
    /// same second-approval flag); the reason is kept as the new stage's note.</summary>
    public async Task<StageDto> AdjustAsync(long projectId, long stageId, StageAdjustmentRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.LifecycleManage);
        var project = await LoadWritableAsync(projectId, ct);
        var reason = ProjectCatalog.Text(r.Reason, "reason", 1000);
        if (reason.Length < 5) throw ValidationException.For("reason", "Nêu lý do điều chỉnh (tối thiểu 5 ký tự).");
        var name = ProjectCatalog.Optional(r.StageName, "stageName", 255);
        return await Db.InTransactionAsync(async () =>
        {
            var orig = await FirstAsync<StageRow>($"SELECT {StageColumns} FROM prj.ProjectStage WITH (UPDLOCK, ROWLOCK) WHERE Id = @stageId AND ProjectId = @projectId AND IsDeleted = 0;",
                new { stageId, projectId }) ?? throw new NotFoundException("Giai đoạn vòng đời", stageId);
            if (orig.Status is not ("COMPLETED" or "SKIPPED"))
                throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ lập giai đoạn điều chỉnh cho giai đoạn đã hoàn thành hoặc đã bỏ qua.");
            var n = await ScalarAsync<int>("SELECT COUNT(*) FROM prj.ProjectStage WHERE AdjustsStageId = @stageId;", new { stageId }) + 1;
            var code = $"{(orig.StageCode.Length > 44 ? orig.StageCode[..44] : orig.StageCode)}_DC{n}";
            var id = await InsertStageAsync(project, code, name ?? $"{orig.StageName} – điều chỉnh {n}", orig.SortOrder, null, null, orig.OwnerUserId, reason,
                orig.RequiresSecondApproval, orig.Id);
            foreach (var c in await QueryAsync<CheckRow>($"SELECT {CheckColumns} FROM prj.ProjectStageCheck WHERE StageId = @stageId ORDER BY SortOrder, Id;", new { stageId }))
                await InsertCheckAsync(project, id, c.CheckCode, c.CheckName, c.SortOrder, c.IsRequired, c.RequiresEvidence);
            await audit.WriteAsync("ADJUST", StageEntity, id, before: new { orig.StageCode, orig.Status }, after: new { code, adjusts = orig.Id, reason },
                legalEntityId: project.LegalEntityId, ct: ct);
            return await StageWithChecksAsync(projectId, id);
        }, ct: ct);
    }

    // ------------------------------------------------------------------ checks

    public async Task<StageCheckDto> SaveCheckAsync(long projectId, long stageId, long? checkId, StageCheckRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.LifecycleManage);
        var project = await LoadWritableAsync(projectId, ct);
        var name = ProjectCatalog.Text(r.CheckName, "checkName", 300);
        return await Db.InTransactionAsync(async () =>
        {
            var stage = await LockOpenStageAsync(projectId, stageId);
            long id;
            if (checkId is null)
            {
                var code = ProjectCatalog.Code(r.CheckCode, "checkCode");
                var order = r.SortOrder ?? (await ScalarAsync<int?>("SELECT MAX(SortOrder) FROM prj.ProjectStageCheck WHERE StageId = @stageId;", new { stageId }) ?? 0) + 10;
                try
                {
                    id = await InsertCheckAsync(project, stageId, code, name, order, r.IsRequired ?? true, r.RequiresEvidence ?? false);
                }
                catch (SqlException e) when (ProjectCatalog.IsUniqueViolation(e))
                {
                    throw new ConflictException($"Mã mục kiểm tra '{code}' đã có trong giai đoạn.", "PRJ_CODE_DUPLICATE");
                }
                await audit.WriteAsync("CREATE", CheckEntity, id, after: new { stage.StageCode, code, name, r.IsRequired, r.RequiresEvidence },
                    legalEntityId: project.LegalEntityId, ct: ct);
            }
            else
            {
                id = checkId.Value;
                var rowVersion = ProjectCatalog.RowVersion(r.RowVersion);
                var before = await CheckAsync(stageId, id);
                // A done / not-applicable item keeps its definition: reset it to PENDING first (audited), then change it.
                if (before.Status != "PENDING" && ((r.IsRequired ?? before.IsRequired) != before.IsRequired || (r.RequiresEvidence ?? before.RequiresEvidence) != before.RequiresEvidence))
                    throw new BusinessRuleException("PRJ_CHECK_RESOLVED", "Đưa mục kiểm tra về Chưa xong trước khi đổi tính bắt buộc / yêu cầu tài liệu.");
                var n = await ExecAsync("""
                    UPDATE prj.ProjectStageCheck SET CheckName = @name, SortOrder = @SortOrder, IsRequired = @IsRequired, RequiresEvidence = @RequiresEvidence,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND StageId = @stageId AND RowVersion = @rowVersion;
                    """, new { name, SortOrder = r.SortOrder ?? before.SortOrder, IsRequired = r.IsRequired ?? before.IsRequired,
                    RequiresEvidence = r.RequiresEvidence ?? before.RequiresEvidence, me.UserId, id, stageId, rowVersion });
                if (n == 0) throw new ConcurrencyConflictException();
                await audit.WriteAsync("UPDATE", CheckEntity, id, before: new { before.CheckName, before.IsRequired, before.RequiresEvidence },
                    after: new { CheckName = name, r.IsRequired, r.RequiresEvidence }, legalEntityId: project.LegalEntityId, ct: ct);
            }
            return (await CheckAsync(stageId, id)).ToDto();
        }, ct: ct);
    }

    /// <summary>PENDING ↔ DONE (evidence document of the project's legal entity when the check requires one) | NOT_APPLICABLE (note required).</summary>
    public async Task<StageCheckDto> SetCheckStatusAsync(long projectId, long stageId, long checkId, StageCheckStatusRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.LifecycleManage);
        var rowVersion = ProjectCatalog.RowVersion(r.RowVersion);
        var status = (r.Status ?? "").Trim().ToUpperInvariant();
        if (!CheckStatuses.Contains(status)) throw ValidationException.For("status", "Một trong: PENDING, DONE, NOT_APPLICABLE.");
        var note = ProjectCatalog.Optional(r.Note, "note", 2000);
        if (status == "NOT_APPLICABLE" && note is null) throw ValidationException.For("note", "Ghi rõ vì sao mục này không áp dụng.");
        var project = await LoadWritableAsync(projectId, ct);
        if (r.EvidenceDocumentId is { } did && (await documents.GetAsync(did, ct))?.LegalEntityId != project.LegalEntityId)
            throw new BusinessRuleException("PRJ_DOCUMENT_INVALID", "Tài liệu chứng minh phải là tài liệu của pháp nhân chủ đầu tư dự án.");
        return await Db.InTransactionAsync(async () =>
        {
            await LockOpenStageAsync(projectId, stageId);
            var before = await CheckAsync(stageId, checkId);
            if (before.Status == status) throw new BusinessRuleException("INVALID_TRANSITION", "Mục kiểm tra đã ở trạng thái này.");
            var evidence = status == "DONE" ? r.EvidenceDocumentId ?? before.EvidenceDocumentId : status == "PENDING" ? null : before.EvidenceDocumentId;
            if (status == "DONE" && before.RequiresEvidence && evidence is null)
                throw new BusinessRuleException("PRJ_CHECK_EVIDENCE_REQUIRED", "Mục này cần đính kèm tài liệu chứng minh.");
            int n;
            try
            {
                n = await ExecAsync("""
                    UPDATE prj.ProjectStageCheck SET Status = @status, EvidenceDocumentId = @evidence, Note = COALESCE(@note, Note),
                        DoneBy = CASE WHEN @status = 'PENDING' THEN NULL ELSE @UserId END, DoneAt = CASE WHEN @status = 'PENDING' THEN NULL ELSE SYSUTCDATETIME() END,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @checkId AND StageId = @stageId AND RowVersion = @rowVersion;
                    """, new { status, evidence, note, me.UserId, checkId, stageId, rowVersion });
            }
            catch (SqlException e) when (e.Number == 51661)
            {
                throw new BusinessRuleException("PRJ_STAGE_LOCKED", "Giai đoạn đã đóng hoặc đang chờ duyệt đóng; mục kiểm tra không sửa được.");
            }
            if (n == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("CHECK_" + status, CheckEntity, checkId, before: new { before.CheckCode, before.Status, before.EvidenceDocumentId },
                after: new { before.CheckCode, Status = status, EvidenceDocumentId = evidence, note }, legalEntityId: project.LegalEntityId, ct: ct);
            return (await CheckAsync(stageId, checkId)).ToDto();
        }, ct: ct);
    }

    // ------------------------------------------------------------------ helpers

    private sealed record ProjectHead(long Id, long LegalEntityId, string Status, string ProjectCode, string ProjectType);

    private async Task<ProjectHead> LoadProjectAsync(long id, string permission, CancellationToken ct)
    {
        var scope = await access.ForPermissionAsync(permission, ct);
        if (!scope.Allows(id)) throw new NotFoundException("Dự án", id);
        return await FirstAsync<ProjectHead>("SELECT Id, LegalEntityId, Status, ProjectCode, ProjectType FROM prj.Project WHERE Id = @id AND IsDeleted = 0;", new { id })
            ?? throw new NotFoundException("Dự án", id);
    }

    /// <summary>Inside the manage scope and not COMPLETED / CANCELLED (ProjectCatalog.TerminalStatuses: the record is closed).</summary>
    private async Task<ProjectHead> LoadWritableAsync(long id, CancellationToken ct)
    {
        var project = await LoadProjectAsync(id, ProjectPermissions.LifecycleManage, ct);
        if (ProjectCatalog.TerminalStatuses.Contains(project.Status))
            throw new BusinessRuleException("PRJ_PROJECT_CLOSED", "Dự án đã hoàn thành hoặc đã hủy; vòng đời chỉ còn để xem.");
        return project;
    }

    private async Task<StageRow> LockOpenStageAsync(long projectId, long stageId)
    {
        var stage = await FirstAsync<StageRow>($"SELECT {StageColumns} FROM prj.ProjectStage WITH (UPDLOCK, ROWLOCK) WHERE Id = @stageId AND ProjectId = @projectId AND IsDeleted = 0;",
            new { stageId, projectId }) ?? throw new NotFoundException("Giai đoạn vòng đời", stageId);
        if (stage.Status is "COMPLETED" or "SKIPPED" or "PENDING_APPROVAL")
            throw new BusinessRuleException("PRJ_STAGE_LOCKED", "Giai đoạn đã đóng hoặc đang chờ duyệt đóng; mục kiểm tra không sửa được (lập giai đoạn điều chỉnh nếu cần).");
        return stage;
    }

    private Task<long> InsertStageAsync(ProjectHead p, string code, string name, int order, DateOnly? plannedStart, DateOnly? plannedEnd, long? owner, string? note,
        bool secondApproval, long? adjusts) =>
        ScalarAsync<long>("""
            INSERT prj.ProjectStage (TenantId, LegalEntityId, ProjectId, StageCode, StageName, SortOrder, PlannedStart, PlannedEnd, OwnerUserId, Note,
                RequiresSecondApproval, AdjustsStageId, CreatedBy)
            VALUES (@TenantId, @LegalEntityId, @ProjectId, @code, @name, @order, @plannedStart, @plannedEnd, @owner, @note, @secondApproval, @adjusts, @UserId);
            SELECT CAST(SCOPE_IDENTITY() AS bigint);
            """, new { me.TenantId, p.LegalEntityId, ProjectId = p.Id, code, name, order, plannedStart, plannedEnd, owner, note, secondApproval, adjusts, me.UserId });

    private Task<long> InsertCheckAsync(ProjectHead p, long stageId, string code, string name, int order, bool required, bool evidence) =>
        ScalarAsync<long>("""
            INSERT prj.ProjectStageCheck (TenantId, StageId, ProjectId, CheckCode, CheckName, SortOrder, IsRequired, RequiresEvidence, CreatedBy)
            VALUES (@TenantId, @stageId, @ProjectId, @code, @name, @order, @required, @evidence, @UserId);
            SELECT CAST(SCOPE_IDENTITY() AS bigint);   -- no OUTPUT: the table has a trigger (V166)
            """, new { me.TenantId, stageId, ProjectId = p.Id, code, name, order, required, evidence, me.UserId });

    private async Task<StageRow> StageAsync(long projectId, long id) =>
        await FirstAsync<StageRow>($"SELECT {StageColumns} FROM prj.ProjectStage WHERE Id = @id AND ProjectId = @projectId AND IsDeleted = 0;", new { id, projectId })
            ?? throw new NotFoundException("Giai đoạn vòng đời", id);

    private async Task<CheckRow> CheckAsync(long stageId, long id) =>
        await FirstAsync<CheckRow>($"SELECT {CheckColumns} FROM prj.ProjectStageCheck WHERE Id = @id AND StageId = @stageId;", new { id, stageId })
            ?? throw new NotFoundException("Mục kiểm tra", id);

    private async Task<StageDto> StageWithChecksAsync(long projectId, long stageId)
    {
        var stage = await StageAsync(projectId, stageId);
        var checks = (await QueryAsync<CheckRow>($"SELECT {CheckColumns} FROM prj.ProjectStageCheck WHERE StageId = @stageId ORDER BY SortOrder, Id;", new { stageId }))
            .Select(c => c.ToDto()).ToList();
        return stage.ToDto() with { Checks = checks };
    }

    private async Task<LifecycleDto> LifecycleAsync(ProjectHead project)
    {
        var stages = (await QueryAsync<StageRow>($"SELECT {StageColumns} FROM prj.ProjectStage WHERE ProjectId = @Id AND IsDeleted = 0 ORDER BY SortOrder, Id;",
            new { project.Id })).ToList();
        var checks = (await QueryAsync<CheckRow>($"SELECT {CheckColumns} FROM prj.ProjectStageCheck WHERE ProjectId = @Id ORDER BY SortOrder, Id;", new { project.Id }))
            .ToLookup(c => c.StageId);
        var list = stages.Select(s => s.ToDto() with { Checks = checks[s.Id].Select(c => c.ToDto()).ToList() }).ToList();
        return new LifecycleDto(project.Id, project.Status, list, list.FirstOrDefault(s => s.Status == "IN_PROGRESS")?.StageCode,
            list.Count(s => s.Status == "COMPLETED"), list.Count(s => s.Status == "SKIPPED"), list.Count);
    }

    private static object Plain(StageRow s) => new { s.StageCode, s.StageName, s.SortOrder, s.PlannedStart, s.PlannedEnd, s.OwnerUserId };

    private sealed record StageRow(long Id, long ProjectId, string StageCode, string StageName, int SortOrder, DateOnly? PlannedStart, DateOnly? PlannedEnd,
        DateOnly? ActualStart, DateOnly? ActualEnd, long? OwnerUserId, string Status, long? CompletedBy, DateTime? CompletedAt, string? StatusReason, string? Note,
        byte[] RowVersion, bool RequiresSecondApproval, long? AdjustsStageId, long? CloseRequestedBy, DateTime? CloseRequestedAt)
    {
        public StageDto ToDto() => new(Id, ProjectId, StageCode, StageName, SortOrder, PlannedStart, PlannedEnd, ActualStart, ActualEnd, OwnerUserId, Status,
            CompletedBy, CompletedAt, StatusReason, Note, Convert.ToBase64String(RowVersion), RequiresSecondApproval, AdjustsStageId, CloseRequestedBy, CloseRequestedAt);
    }

    private sealed record CheckRow(long Id, long StageId, long ProjectId, string CheckCode, string CheckName, int SortOrder, bool IsRequired, bool RequiresEvidence,
        string Status, long? EvidenceDocumentId, long? DoneBy, DateTime? DoneAt, string? Note, byte[] RowVersion)
    {
        public StageCheckDto ToDto() => new(Id, StageId, ProjectId, CheckCode, CheckName, SortOrder, IsRequired, RequiresEvidence, Status, EvidenceDocumentId,
            DoneBy, DoneAt, Note, Convert.ToBase64String(RowVersion));
    }
}

/// <summary>
/// The suggested lifecycle of a real-estate development project (ADR-113). A reference checklist only – names follow common Vietnamese practice,
/// no step is a legal requirement imposed by the system: which permits apply depends on the project (cần đối chiếu văn bản gốc / pháp chế), so every
/// item can be marked "not applicable" with a note, renamed or made optional, and stages can be skipped or added.
/// </summary>
public static class LifecycleTemplate
{
    public const string Version = "A02-2026-12";
    public sealed record Check(string Code, string Name, bool RequiresEvidence = false, bool IsRequired = true);
    /// <param name="RequiresSecondApproval">LD-041: closing the stage needs a second person (workflow PROJECT_STAGE_CLOSE).</param>
    public sealed record Stage(string Code, string Name, IReadOnlyList<Check> Checks, bool RequiresSecondApproval = false);

    public static readonly IReadOnlyList<Stage> Stages =
    [
        new("MARKET_RESEARCH", "Nghiên cứu thị trường", [new("MARKET_REPORT", "Báo cáo nghiên cứu thị trường", true), new("PRODUCT_POSITIONING", "Định vị sản phẩm và khách hàng mục tiêu")]),
        new("LAND_SOURCING", "Tìm kiếm và tiếp cận quỹ đất", [new("PARCELS_REGISTERED", "Thửa / khu đất đã nhập sổ quỹ đất"), new("LAND_ACCESS_PLAN", "Phương thức tiếp cận đất (nhận chuyển nhượng, đấu giá, đấu thầu, hợp tác…)")]),
        new("LAND_DUE_DILIGENCE", "Thẩm định pháp lý đất", [new("LAND_LEGAL_VERIFIED", "Pháp lý thửa đất đã xác minh với giấy tờ gốc", true), new("PLANNING_CONFORMITY", "Đối chiếu quy hoạch, kế hoạch sử dụng đất")]),
        new("INVESTMENT_ANALYSIS", "Phân tích hiệu quả đầu tư", [new("FEASIBILITY_STUDY", "Báo cáo tiền khả thi / khả thi", true), new("INVESTMENT_CASE_APPROVED", "Phương án đầu tư đã duyệt nội bộ")]),
        new("INVESTMENT_POLICY", "Chấp thuận chủ trương đầu tư", [new("POLICY_DECISION", "Văn bản chấp thuận chủ trương đầu tư / chấp thuận nhà đầu tư", true)], true),
        new("PLANNING_DESIGN", "Quy hoạch và thiết kế", [new("DETAILED_PLAN", "Quy hoạch chi tiết 1/500 hoặc tổng mặt bằng được phê duyệt", true), new("BASIC_DESIGN", "Thiết kế cơ sở được thẩm định", true)], true),
        new("LAND_ALLOCATION", "Giao đất / cho thuê đất", [new("LAND_ALLOCATION_DECISION", "Quyết định giao đất / cho thuê đất", true), new("LAND_FINANCIAL_OBLIGATION", "Hoàn thành nghĩa vụ tài chính về đất")]),
        new("PERMITS", "Giấy phép và thủ tục xây dựng", [new("ENVIRONMENT", "Thủ tục môi trường theo quy định áp dụng", true), new("FIRE_SAFETY", "Thẩm duyệt thiết kế phòng cháy chữa cháy", true), new("CONSTRUCTION_PERMIT", "Giấy phép xây dựng hoặc căn cứ miễn phép", true)], true),
        new("TOTAL_INVESTMENT", "Tổng mức đầu tư và ngân sách", [new("TOTAL_INVESTMENT_APPROVED", "Tổng mức đầu tư được phê duyệt", true), new("BUDGET_APPROVED", "Ngân sách dự án đã duyệt trên hệ thống")]),
        new("CONTRACTOR_SELECTION", "Lựa chọn nhà thầu", [new("PROCUREMENT_PLAN", "Kế hoạch lựa chọn nhà thầu"), new("MAIN_CONTRACTS", "Hợp đồng tư vấn / thi công chính đã ký", true)]),
        new("CONSTRUCTION", "Thi công xây dựng", [new("GROUNDBREAKING", "Thông báo khởi công"), new("SCHEDULE_BASELINE", "Tiến độ cơ sở và mốc thi công đã lập"), new("QUALITY_PLAN", "Kế hoạch quản lý chất lượng, giám sát")]),
        new("SALES_LAUNCH", "Mở bán", [new("SALES_ELIGIBILITY", "Cổng mở bán đã mở sau khi pháp chế xác nhận điều kiện"), new("PRICE_LIST_APPROVED", "Bảng giá và chính sách bán hàng đã duyệt")], true),
        new("ACCEPTANCE", "Nghiệm thu hoàn thành", [new("COMPLETION_ACCEPTANCE", "Biên bản nghiệm thu hoàn thành công trình", true), new("AUTHORITY_ACCEPTANCE", "Kết quả kiểm tra công tác nghiệm thu của cơ quan nhà nước (nếu thuộc diện)", true)]),
        new("HANDOVER", "Bàn giao", [new("HANDOVER_PLAN", "Kế hoạch bàn giao đã duyệt"), new("HANDOVER_DONE", "Đã bàn giao các căn đủ điều kiện")]),
        new("WARRANTY", "Bảo hành", [new("WARRANTY_TRACKING", "Theo dõi và xử lý yêu cầu bảo hành"), new("WARRANTY_RETENTION", "Bảo lãnh / giữ lại bảo hành theo hợp đồng thi công")]),
        new("SETTLEMENT", "Quyết toán", [new("CONTRACT_SETTLEMENT", "Quyết toán các hợp đồng nhà thầu"), new("INVESTMENT_SETTLEMENT", "Quyết toán vốn đầu tư / chi phí dự án", true), new("OWNER_CERTIFICATES", "Thủ tục cấp giấy chứng nhận cho khách hàng")]),
        new("CLOSURE", "Đóng dự án", [new("OPEN_ITEMS_REVIEWED", "Rà soát công nợ, khiếu nại, bảo hành còn mở"), new("CLOSURE_REPORT", "Báo cáo tổng kết dự án", true)]),
    ];

    private static readonly Stage Operation = new("OPERATION", "Vận hành và quản lý cho thuê",
        [new("OPERATOR_CONTRACT", "Hợp đồng / phương án đơn vị vận hành", true), new("RENTAL_PROGRAM", "Chương trình cho thuê / cam kết thuê lại (nếu có)", IsRequired: false)]);

    private static Stage Leasing(string name, string eligibility) => new("LEASING_LAUNCH", name,
        [new("LEASE_ELIGIBILITY", eligibility, true), new("RENTAL_PRICE_APPROVED", "Biểu giá thuê và chính sách cho thuê đã duyệt")], true);

    /// <summary>
    /// LD-041: the standard template of a project type – apartment (RESIDENTIAL_APARTMENT, and the types without their own: LANDED_HOUSING,
    /// MIXED_USE, OTHER), land plots (LAND_PLOTS), industrial park (INDUSTRIAL), resort (RESORT), leasing (COMMERCIAL). Legal stages (investment
    /// policy, 1/500 plan, construction permit, eligibility to sell / lease) require a second approval. A suggestion only; tenants edit their copy.
    /// </summary>
    public static IReadOnlyList<Stage> For(string projectType)
    {
        IReadOnlyList<Stage> Map(Func<Stage, IEnumerable<Stage>> f) => Stages.SelectMany(f).ToList();
        return projectType switch
        {
            "LAND_PLOTS" => Map(s => s.Code == "CONSTRUCTION"
                ? [new("CONSTRUCTION", "Đầu tư xây dựng hạ tầng kỹ thuật", [new("GROUNDBREAKING", "Thông báo khởi công"), new("SCHEDULE_BASELINE", "Tiến độ cơ sở và mốc thi công đã lập"),
                    new("INFRASTRUCTURE_ACCEPTED", "Nghiệm thu hạ tầng kỹ thuật theo quy hoạch", true)])]
                : [s]),
            "INDUSTRIAL" => Map(s => s.Code switch
            {
                "CONSTRUCTION" => [new("CONSTRUCTION", "Đầu tư xây dựng hạ tầng khu công nghiệp", [new("GROUNDBREAKING", "Thông báo khởi công"),
                    new("SCHEDULE_BASELINE", "Tiến độ cơ sở và mốc thi công đã lập"), new("WASTEWATER_PLANT", "Hệ thống xử lý nước thải tập trung đã vận hành", true)])],
                "SALES_LAUNCH" => [Leasing("Thu hút nhà đầu tư thứ cấp, cho thuê lại đất", "Đủ điều kiện cho thuê lại đất đã xây dựng hạ tầng")],
                "WARRANTY" => [s, Operation],
                _ => [s],
            }),
            "RESORT" => Map(s => s.Code == "WARRANTY" ? [s, Operation] : [s]),
            "COMMERCIAL" => Map(s => s.Code switch
            {
                "SALES_LAUNCH" => [Leasing("Mở cho thuê", "Đủ điều kiện đưa công trình vào kinh doanh cho thuê")],
                "HANDOVER" => [new("HANDOVER", "Bàn giao mặt bằng cho bên thuê", [new("HANDOVER_PLAN", "Kế hoạch bàn giao mặt bằng đã duyệt"), new("HANDOVER_DONE", "Đã bàn giao mặt bằng cho bên thuê")])],
                "WARRANTY" => [s, Operation],
                _ => [s],
            }),
            _ => Stages,
        };
    }
}
