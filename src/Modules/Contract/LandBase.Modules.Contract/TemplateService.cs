using LandBase.Modules.Contract.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Contract;

public sealed record TemplateRequest(long? LegalEntityId, string? TemplateCode, string? TemplateName, string? ContractKind, long? ProjectId, long? DocumentId,
    DateOnly? EffectiveFrom, DateOnly? EffectiveTo);
public sealed record TemplateActionRequest(string? RowVersion, string? Reason);
public sealed record TemplateListQuery(string? ContractKind = null, string? Status = null, long? ProjectId = null, int Page = 1, int PageSize = 50);
public sealed record TemplateDto(long Id, long LegalEntityId, string TemplateCode, string TemplateName, string ContractKind, long? ProjectId, int VersionNo,
    long DocumentId, int DocumentVersionNo, DateOnly EffectiveFrom, DateOnly? EffectiveTo, string Status, long? CreatedBy, DateTime CreatedAt,
    long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? CloseReason, string RowVersion);

/// <summary>
/// Contract templates (02 §8, 03 §3.6, ADR-020): a version is a file written by legal (stored in doc) with its kind, optional project and
/// effective dates; it is usable once approved through workflow CONTRACT_TEMPLATE by someone other than its author. A new wording is a new
/// version of the same code. No field merge in this slice: the contract file of each deal is prepared from the template and uploaded.
/// </summary>
public sealed class TemplateService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IDocumentDirectory documents, IProjectDirectory projects,
    IWorkflowEngine workflow, IAuditLog audit, IClock clock) : RepositoryBase(db)
{
    public const string Entity = "ctr.ContractTemplate";

    public async Task<TemplateDto> CreateAsync(TemplateRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.TemplateManage);
        var le = Input.Required(r.LegalEntityId, "legalEntityId");
        if (!me.LegalEntityIds.Contains(le)) throw new ForbiddenException("Pháp nhân ngoài phạm vi làm việc của bạn.");
        var code = Input.Code(r.TemplateCode, "templateCode");
        var name = Input.Text(r.TemplateName, "templateName", 255);
        var kind = Input.OneOf(r.ContractKind, "contractKind", ContractStatus.TemplateKinds);
        var from = Input.Required(r.EffectiveFrom, "effectiveFrom");
        if (r.EffectiveTo is { } to && to < from) throw ValidationException.For("effectiveTo", "Phải từ ngày hiệu lực trở đi.");
        if (r.ProjectId is { } pid && (await projects.GetProjectAsync(pid, ct))?.LegalEntityId != le)
            throw ValidationException.For("projectId", "Dự án không thuộc pháp nhân.");
        var doc = await RequireDocumentAsync(Input.Required(r.DocumentId, "documentId"), le, "documentId", ct);
        try
        {
            var id = await Db.InTransactionAsync(async () =>
            {
                var version = await ScalarAsync<int>("""
                    SELECT ISNULL(MAX(VersionNo), 0) + 1 FROM ctr.ContractTemplate WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @TenantId AND TemplateCode = @code;
                    """, new { me.TenantId, code });
                var other = await FirstAsync<(long LegalEntityId, string ContractKind)>("""
                    SELECT TOP 1 LegalEntityId, ContractKind FROM ctr.ContractTemplate WHERE TenantId = @TenantId AND TemplateCode = @code ORDER BY VersionNo DESC;
                    """, new { me.TenantId, code });
                if (other != default && (other.LegalEntityId != le || other.ContractKind != kind))
                    throw new BusinessRuleException("CTR_TEMPLATE_CODE_MISMATCH", "Mã mẫu đã dùng cho pháp nhân / loại hợp đồng khác.");
                var newId = await ScalarAsync<long>("""
                    INSERT INTO ctr.ContractTemplate (TenantId, LegalEntityId, TemplateCode, TemplateName, ContractKind, ProjectId, VersionNo, DocumentId,
                        DocumentVersionNo, EffectiveFrom, EffectiveTo, Status, CreatedBy)
                    OUTPUT INSERTED.Id
                    VALUES (@TenantId, @le, @code, @name, @kind, @ProjectId, @version, @DocId, @DocVersion, @from, @EffectiveTo, 'DRAFT', @UserId);
                    """, new { me.TenantId, le, code, name, kind, r.ProjectId, version, DocId = doc.Id, DocVersion = doc.CurrentVersionNo, from, r.EffectiveTo,
                    me.UserId });
                await audit.WriteAsync("CREATE", Entity, newId, after: new { code, version, kind, r.ProjectId, doc.Id, doc.CurrentVersionNo, from, r.EffectiveTo },
                    legalEntityId: le, ct: ct);
                return newId;
            }, ct: ct);
            return await GetAsync(id, ct);
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        {
            throw new ConflictException("Phiên bản mẫu vừa được người khác tạo. Thử lại.", "CTR_TEMPLATE_EXISTS");
        }
    }

    /// <summary>DRAFT → PENDING_APPROVAL; workflow CONTRACT_TEMPLATE (the author is excluded from approvers).</summary>
    public async Task<TemplateDto> SubmitAsync(long id, TemplateActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.TemplateManage);
        var rv = Input.RowVersion(r.RowVersion);
        var t = await GetAsync(id, ct);
        if (t.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình mẫu đang nháp.");
        await RequireDocumentAsync(t.DocumentId, t.LegalEntityId, "documentId", ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ctr.ContractTemplate SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = @now, UpdatedAt = SYSUTCDATETIME(),
                        UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;
                    """, new { id, me.UserId, now = clock.UtcNow, rv }) == 0)
                throw new ConcurrencyConflictException();
            await workflow.SubmitAsync(new WorkflowSubmission(TemplateWorkflowHandler.Type, id, $"Mẫu hợp đồng {t.TemplateCode} v{t.VersionNo} – {t.TemplateName}",
                $"{t.TemplateCode}-v{t.VersionNo}", null, t.LegalEntityId, TemplateWorkflowHandler.Standard, new[] { t.CreatedBy ?? me.UserId, me.UserId }.Distinct().ToList()), ct);
            await audit.WriteAsync("SUBMIT", Entity, id, before: new { Status = "DRAFT" }, after: new { Status = "PENDING_APPROVAL" }, legalEntityId: t.LegalEntityId,
                ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>DRAFT → CANCELLED.</summary>
    public Task<TemplateDto> DiscardAsync(long id, TemplateActionRequest r, CancellationToken ct = default) =>
        CloseAsync(id, r, "DRAFT", "CANCELLED", "DISCARD", "Chỉ bỏ mẫu đang nháp (đang chờ duyệt thì rút lại trước).", ct);

    /// <summary>APPROVED → RETIRED: no new contract uses it; contracts already drafted keep it (check TEMPLATE_CURRENT fails for drafts).</summary>
    public Task<TemplateDto> RetireAsync(long id, TemplateActionRequest r, CancellationToken ct = default) =>
        CloseAsync(id, r, "APPROVED", "RETIRED", "RETIRE", "Chỉ ngừng dùng mẫu đã duyệt.", ct);

    private async Task<TemplateDto> CloseAsync(long id, TemplateActionRequest r, string from, string to, string action, string message, CancellationToken ct)
    {
        permissions.Ensure(ContractPermissions.TemplateManage);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var t = await GetAsync(id, ct);
        if (t.Status != from) throw new BusinessRuleException("INVALID_TRANSITION", message);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ctr.ContractTemplate SET Status = @to, CloseReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = @from AND RowVersion = @rv;
                    """, new { id, to, from, reason, me.UserId, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync(action, Entity, id, before: new { Status = from }, after: new { Status = to, reason }, legalEntityId: t.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<TemplateDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.TemplateView);
        return Map(await FirstAsync<Row>($"{Select} WHERE Id = @id AND IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Mẫu hợp đồng", id));
    }

    public async Task<PagedResult<TemplateDto>> ListAsync(TemplateListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.TemplateView);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var p = new
        {
            kind = Input.OptionalOneOf(q.ContractKind, "contractKind", ContractStatus.TemplateKinds),
            status = Input.OptionalOneOf(q.Status, "status", ContractStatus.TemplateStatuses), q.ProjectId, skip = (page - 1) * size, size,
        };
        const string where = """
            WHERE IsDeleted = 0 AND (@kind IS NULL OR ContractKind = @kind) AND (@status IS NULL OR Status = @status)
              AND (@ProjectId IS NULL OR ProjectId IS NULL OR ProjectId = @ProjectId)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM ctr.ContractTemplate {where};", p);
        var rows = (await QueryAsync<Row>($"{Select} {where} ORDER BY TemplateCode, VersionNo DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", p))
            .Select(Map).ToList();
        return new PagedResult<TemplateDto>(rows, page, size, total);
    }

    internal async Task<DocumentRef> RequireDocumentAsync(long documentId, long legalEntityId, string field, CancellationToken ct)
    {
        var doc = await documents.GetAsync(documentId, ct);
        if (doc is null || doc.LegalEntityId != legalEntityId) throw ValidationException.For(field, "Tài liệu không tồn tại hoặc không thuộc pháp nhân.");
        return doc;
    }

    internal const string Select = """
        SELECT Id, LegalEntityId, TemplateCode, TemplateName, ContractKind, ProjectId, VersionNo, DocumentId, DocumentVersionNo, EffectiveFrom, EffectiveTo,
               Status, CreatedBy, CreatedAt, SubmittedBy, SubmittedAt, ApprovedBy, ApprovedAt, CloseReason, RowVersion
        FROM ctr.ContractTemplate
        """;

    internal sealed record Row(long Id, long LegalEntityId, string TemplateCode, string TemplateName, string ContractKind, long? ProjectId, int VersionNo,
        long DocumentId, int DocumentVersionNo, DateOnly EffectiveFrom, DateOnly? EffectiveTo, string Status, long? CreatedBy, DateTime CreatedAt,
        long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? CloseReason, byte[] RowVersion);

    internal static TemplateDto Map(Row x) => new(x.Id, x.LegalEntityId, x.TemplateCode, x.TemplateName, x.ContractKind, x.ProjectId, x.VersionNo, x.DocumentId,
        x.DocumentVersionNo, x.EffectiveFrom, x.EffectiveTo, x.Status, x.CreatedBy, x.CreatedAt, x.SubmittedBy, x.SubmittedAt, x.ApprovedBy, x.ApprovedAt,
        x.CloseReason, Convert.ToBase64String(x.RowVersion));
}

/// <summary>End of a CONTRACT_TEMPLATE approval: APPROVED (not by the author) / REJECTED / back to DRAFT.</summary>
public sealed class TemplateWorkflowHandler(IDbSession db, IAuditLog audit, IClock clock) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string Type = "CONTRACT_TEMPLATE";
    public const string Standard = "STANDARD";

    public static WorkflowDocumentType Registration => new(Type, "Duyệt mẫu hợp đồng", ContractModule.Code, ContractPermissions.TemplateApprove, [Standard]);

    public string DocumentType => Type;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var t = await LoadAsync(o.DocumentId);
        if (o.ActorUserId == t.CreatedBy) throw new BusinessRuleException("WF_SELF_APPROVAL", "Người soạn mẫu không tự duyệt.");
        await SetAsync(o, t, "APPROVED", "APPROVE", true, ct);
    }

    public async Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "REJECTED", "REJECT", false, ct);
    public async Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "RETURN", false, ct);
    public async Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "WITHDRAW", false, ct);

    private async Task<(long Id, long LegalEntityId, string Status, long? CreatedBy)> LoadAsync(long id)
    {
        var t = await FirstAsync<(long Id, long LegalEntityId, string Status, long? CreatedBy)>(
            "SELECT Id, LegalEntityId, Status, CreatedBy FROM ctr.ContractTemplate WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;", new { id });
        if (t == default) throw new NotFoundException("Mẫu hợp đồng", id);
        if (t.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Mẫu không ở trạng thái chờ duyệt.");
        return t;
    }

    private async Task SetAsync(WorkflowOutcome o, (long Id, long LegalEntityId, string Status, long? CreatedBy) t, string to, string action, bool approve,
        CancellationToken ct)
    {
        await ExecAsync("""
            UPDATE ctr.ContractTemplate SET Status = @to, ApprovedBy = CASE WHEN @approve = 1 THEN @ActorUserId END,
                ApprovedAt = CASE WHEN @approve = 1 THEN @now END, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { to, approve, o.ActorUserId, now = clock.UtcNow, t.Id });
        await audit.WriteAsync(action, TemplateService.Entity, t.Id, before: new { t.Status }, after: new { Status = to, o.Comment, WorkflowInstanceId = o.InstanceId },
            legalEntityId: t.LegalEntityId, ct: ct);
    }
}
