using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Workflow;

public sealed record TaskListItem(long TaskId, long InstanceId, string DocumentType, long DocumentId, string? DocumentNo, string Title,
    decimal? Amount, long? LegalEntityId, int StepNo, string StepName, string Status, DateTime? DueAt, DateTime? ActedAt, long SubmittedBy,
    DateTime SubmittedAt, long? DelegatedFromUserId, string InstanceStatus, string RowVersion)
{
    public bool IsOverdue => Status == "PENDING" && DueAt is { } d && d < DateTime.UtcNow;
}

public sealed record InstanceTask(long Id, int StepNo, string StepName, long AssigneeUserId, string? AssigneeName, long? DelegatedFromUserId,
    string Status, DateTime? DueAt, DateTime? ActedAt, string? Comment);
/// <param name="IsSelfApproval">ADR-129: an APPROVE by the submitter / a person the module excludes, on a request whose workflow allowed it ("Tự duyệt").</param>
public sealed record InstanceHistory(long Id, string Action, long? ActorUserId, string? ActorName, long? TaskId, string? Comment, DateTime CreatedAt,
    bool IsSelfApproval);
public sealed record InstanceDetail(long Id, long DefinitionId, string DocumentType, long DocumentId, string? DocumentNo, string Title, decimal? Amount,
    long? LegalEntityId, string? Variant, int CurrentStepNo, long SubmittedBy, string? SubmittedByName, DateTime SubmittedAt, DateTime? CompletedAt,
    string Status, bool AllowSelfApproval)
{
    public IReadOnlyList<InstanceTask> Tasks { get; init; } = [];
    public IReadOnlyList<InstanceHistory> History { get; init; } = [];
}

/// <summary>
/// Read side of the approval engine. A request is visible to its participants (submitter, approvers, delegators) and to holders of
/// wf.instance.view whose working legal entities include the request's legal entity; to anyone else it does not exist.
/// </summary>
public sealed class WorkflowQueries(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IUserDirectory users) : RepositoryBase(db)
{
    public async Task<PagedResult<TaskListItem>> MyTasksAsync(string? box, string? documentType, int page, int pageSize)
    {
        var done = string.Equals(box, "done", StringComparison.OrdinalIgnoreCase);
        if (box is not null && !done && !string.Equals(box, "inbox", StringComparison.OrdinalIgnoreCase))
            throw ValidationException.For("box", "inbox hoặc done.");
        var q = new ListQuery { Page = page, PageSize = pageSize };
        var where = done
            ? "t.AssigneeUserId = @UserId AND t.Status IN ('APPROVED','REJECTED','RETURNED','DELEGATED')"
            : "t.AssigneeUserId = @UserId AND t.Status = 'PENDING' AND i.Status = 'PENDING'";
        var args = new { me.UserId, documentType, q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"""
            SELECT COUNT(*) FROM wf.WorkflowTask t JOIN wf.WorkflowInstance i ON i.Id = t.InstanceId
            WHERE {where} AND i.IsDeleted = 0 AND (@documentType IS NULL OR i.DocumentType = @documentType);
            """, args);
        var rows = await QueryAsync<(long TaskId, long InstanceId, string DocumentType, long DocumentId, string? DocumentNo, string Title, decimal? Amount,
            long? LegalEntityId, int StepNo, string StepName, string Status, DateTime? DueAt, DateTime? ActedAt, long SubmittedBy, DateTime SubmittedAt,
            long? DelegatedFromUserId, string InstanceStatus, byte[] RowVersion)>($"""
            SELECT t.Id, i.Id, i.DocumentType, i.DocumentId, i.DocumentNo, i.Title, i.Amount, i.LegalEntityId, t.StepNo, s.StepName, t.Status, t.DueAt,
                   t.ActedAt, i.SubmittedBy, i.SubmittedAt, t.DelegatedFromUserId, i.Status, t.RowVersion
            FROM wf.WorkflowTask t JOIN wf.WorkflowInstance i ON i.Id = t.InstanceId JOIN wf.WorkflowStep s ON s.Id = t.StepId
            WHERE {where} AND i.IsDeleted = 0 AND (@documentType IS NULL OR i.DocumentType = @documentType)
            ORDER BY {(done ? "t.ActedAt DESC" : "CASE WHEN t.DueAt IS NULL THEN 1 ELSE 0 END, t.DueAt, t.Id")}
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """, args);
        var items = rows.Select(r => new TaskListItem(r.TaskId, r.InstanceId, r.DocumentType, r.DocumentId, r.DocumentNo, r.Title, r.Amount,
            r.LegalEntityId, r.StepNo, r.StepName, r.Status, r.DueAt, r.ActedAt, r.SubmittedBy, r.SubmittedAt, r.DelegatedFromUserId,
            r.InstanceStatus, Convert.ToBase64String(r.RowVersion))).ToList();
        return new PagedResult<TaskListItem>(items, q.Page, q.PageSize, total);
    }

    public async Task<InstanceDetail> GetInstanceAsync(long id, CancellationToken ct = default) =>
        await TryGetVisibleAsync(id, ct) ?? throw new NotFoundException("Phiên phê duyệt", id);

    /// <summary>The latest approval request of a document, or null when there is none the caller may see.</summary>
    public async Task<InstanceDetail?> GetLatestForDocumentAsync(string documentType, long documentId, CancellationToken ct = default)
    {
        var id = await FirstAsync<long?>("""
            SELECT TOP (1) Id FROM wf.WorkflowInstance WHERE DocumentType = @documentType AND DocumentId = @documentId AND IsDeleted = 0
            ORDER BY Id DESC;
            """, new { documentType, documentId });
        return id is null ? null : await TryGetVisibleAsync(id.Value, ct);
    }

    private async Task<InstanceDetail?> TryGetVisibleAsync(long id, CancellationToken ct)
    {
        var detail = await FirstAsync<InstanceDetail>("""
            SELECT Id, DefinitionId, DocumentType, DocumentId, DocumentNo, Title, Amount, LegalEntityId, Variant, CurrentStepNo, SubmittedBy,
                   CAST(NULL AS nvarchar(150)) AS SubmittedByName, SubmittedAt, CompletedAt, Status, AllowSelfApproval
            FROM wf.WorkflowInstance WHERE Id = @id AND IsDeleted = 0;
            """, new { id });
        if (detail is null) return null;
        var participant = await ScalarAsync<int>(WorkflowSql.Participates, new { InstanceId = id, me.UserId }) > 0;
        var viewer = permissions.Has(PlatformPermissions.WorkflowInstanceView)
                     && (detail.LegalEntityId is null || me.LegalEntityIds.Contains(detail.LegalEntityId.Value));
        if (!participant && !viewer) return null;

        var tasks = (await QueryAsync<InstanceTask>("""
            SELECT t.Id, t.StepNo, s.StepName, t.AssigneeUserId, CAST(NULL AS nvarchar(150)) AS AssigneeName, t.DelegatedFromUserId, t.Status, t.DueAt,
                   t.ActedAt, t.Comment
            FROM wf.WorkflowTask t JOIN wf.WorkflowStep s ON s.Id = t.StepId WHERE t.InstanceId = @id ORDER BY t.StepNo, t.Id;
            """, new { id })).ToList();
        var history = (await QueryAsync<InstanceHistory>("""
            SELECT Id, Action, ActorUserId, CAST(NULL AS nvarchar(150)) AS ActorName, TaskId, Comment, CreatedAt, IsSelfApproval
            FROM wf.WorkflowHistory WHERE InstanceId = @id ORDER BY Id;
            """, new { id })).ToList();
        var ids = tasks.Select(t => t.AssigneeUserId).Concat(history.Where(h => h.ActorUserId is not null).Select(h => h.ActorUserId!.Value))
            .Append(detail.SubmittedBy).Distinct().ToList();
        var names = (await users.GetUsersAsync(ids, ct)).ToDictionary(u => u.Id, u => u.FullName);
        return detail with
        {
            SubmittedByName = names.GetValueOrDefault(detail.SubmittedBy),
            Tasks = tasks.Select(t => t with { AssigneeName = names.GetValueOrDefault(t.AssigneeUserId) }).ToList(),
            History = history.Select(h => h with { ActorName = h.ActorUserId is { } a ? names.GetValueOrDefault(a) : null }).ToList(),
        };
    }
}
