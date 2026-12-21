namespace LandBase.Platform.Abstractions;

/// <summary>
/// A kind of document that goes through approval (03 §4). Declared in code by its owning module; the tenant configures who approves it
/// (wf.WorkflowDefinition), but never <i>what permission</i> an approver must hold: every assignee must hold <see cref="ApprovePermission"/>
/// for the document's legal entity, at task creation and again when acting. So a workflow definition cannot route an approval to someone
/// who is not entitled to make it.
/// </summary>
/// <param name="Variants">Allowed values of WorkflowDefinition.Variant (e.g. the rule category for BUSINESS_RULE); empty = no variants.</param>
/// <param name="SupportsReturn">Whether an approver may return the document for revision (otherwise only approve / reject).</param>
public sealed record WorkflowDocumentType(string Code, string Name, string ModuleCode, string ApprovePermission,
    IReadOnlyList<string> Variants, bool SupportsReturn = true)
{
    public static bool IsValidCode(string code) => System.Text.RegularExpressions.Regex.IsMatch(code, "^[A-Z][A-Z0-9_]{1,49}$");
}

/// <summary>Starting approval of a document. Called by the owning module inside its own transaction, after it moved the document to its
/// "pending approval" state.</summary>
/// <param name="ExcludedApproverIds">People who must not approve this document besides the submitter (SoD, 05 §9): its creator, the person
/// the document is about, ...</param>
public sealed record WorkflowSubmission(string DocumentType, long DocumentId, string Title, string? DocumentNo = null, decimal? Amount = null,
    long? LegalEntityId = null, string? Variant = null, IReadOnlyCollection<long>? ExcludedApproverIds = null);

public static class WorkflowActions
{
    public const string Approve = "APPROVE";
    public const string Reject = "REJECT";
    public const string Return = "RETURN";
    public const string Delegate = "DELEGATE";
    public static readonly IReadOnlyList<string> All = [Approve, Reject, Return, Delegate];
}

public sealed record WorkflowActRequest(string Action, string? Comment, long? DelegateToUserId = null, string? RowVersion = null);

/// <summary>What the engine tells the owning module when an approval ends. <see cref="ActorUserId"/> made the final decision.</summary>
public sealed record WorkflowOutcome(long InstanceId, string DocumentType, long DocumentId, string Status, long SubmittedBy, long ActorUserId,
    string? Comment);

/// <summary>Owning module's reaction to the end of an approval; runs inside the engine's transaction (a throw rolls the decision back).</summary>
public interface IWorkflowDocumentHandler
{
    string DocumentType { get; }
    Task OnApprovedAsync(WorkflowOutcome outcome, CancellationToken ct);
    Task OnRejectedAsync(WorkflowOutcome outcome, CancellationToken ct);
    Task OnReturnedAsync(WorkflowOutcome outcome, CancellationToken ct);
    /// <summary>The submitter withdrew the request. Not called for <see cref="IWorkflowEngine.WithdrawAsync"/>: there the module changes its
    /// own document in the same transaction.</summary>
    Task OnCancelledAsync(WorkflowOutcome outcome, CancellationToken ct);
}

public interface IWorkflowEngine
{
    /// <summary>Starts approval; must run inside the caller's transaction. Returns the instance id.</summary>
    Task<long> SubmitAsync(WorkflowSubmission submission, CancellationToken ct = default);

    /// <summary>The current user's pending task on a document, if any (for the "approve" shortcuts of document APIs, 06 §1.8).</summary>
    Task<long?> FindMyPendingTaskAsync(string documentType, long documentId, CancellationToken ct = default);

    /// <summary>Approve / reject / return / delegate a task assigned to the current user. Returns the instance id.</summary>
    Task<long> ActAsync(long taskId, WorkflowActRequest request, CancellationToken ct = default);

    /// <summary>The owning module withdraws a pending approval (e.g. the document was deleted); the module checked its own permission.
    /// Runs inside the caller's transaction. No pending approval: nothing happens.</summary>
    Task WithdrawAsync(string documentType, long documentId, string reason, CancellationToken ct = default);
}

/// <summary>
/// Only the withdrawal of <see cref="IWorkflowEngine.WithdrawAsync"/>, for hosts without the full engine (the Worker: a job that closes a document
/// – e.g. an expired hold – withdraws its pending approval so no task is left in anyone's inbox). Same semantics: inside the caller's transaction,
/// the handler is not called, no pending approval = nothing happens. The actor is the scope's data context (the system actor in a job).
/// </summary>
public interface IWorkflowWithdrawal
{
    Task WithdrawAsync(string documentType, long documentId, string reason, CancellationToken ct = default);
}

/// <summary>
/// Who holds a permission for a legal entity (05 §3.4 reverse query "who may do X on Y"), used to find approvers.
/// Considers active INTERNAL users only, active and currently valid role assignments, the assignment scope's legal entities and the
/// tenant administrator's implicit set. Project / owner scope dimensions are not yet considered (Scope Resolver, E1).
/// </summary>
public interface IPermissionDirectory
{
    /// <param name="legalEntityId">null: the grant must not be restricted to particular legal entities.</param>
    /// <param name="candidates">null: search all users; otherwise filter these.</param>
    Task<IReadOnlySet<long>> UsersHoldingAsync(string permissionCode, long? legalEntityId, IReadOnlyCollection<long>? candidates,
        CancellationToken ct = default);
}

/// <summary>In-app notification written in the caller's transaction (it disappears with a rolled-back change).</summary>
public interface INotificationSink
{
    Task NotifyAsync(IEnumerable<long> userIds, string category, string title, string? body, string? entityType, long? entityId,
        CancellationToken ct = default);
}

/// <summary>
/// Reporting lines used by the approver types DEPARTMENT_HEAD and DIRECT_MANAGER (ADR-074). Implemented by M02 HR (hr.EmployeeProfile,
/// hr.Department); the workflow engine never reads HR tables. Only a resolved person is returned – whether they may approve (permission on the
/// document's legal entity, not the submitter / excluded, four eyes per level) is decided by the engine as for every other approver type.
/// </summary>
public interface IOrgReportingLines
{
    /// <summary>Direct manager of the user's ACTIVE employee profile in the current tenant; null when none.</summary>
    Task<long?> DirectManagerOfAsync(long userId, CancellationToken ct = default);

    /// <summary>Head of the (active) department of the user's ACTIVE employee profile in the current tenant; null when none.</summary>
    Task<long?> DepartmentHeadOfAsync(long userId, CancellationToken ct = default);
}

/// <summary>No organisation chart: DEPARTMENT_HEAD / DIRECT_MANAGER resolve to nobody (WF_NO_APPROVER). Replaced when M02 HR is registered.</summary>
public sealed class NoOrgReportingLines : IOrgReportingLines
{
    public Task<long?> DirectManagerOfAsync(long userId, CancellationToken ct = default) => Task.FromResult<long?>(null);
    public Task<long?> DepartmentHeadOfAsync(long userId, CancellationToken ct = default) => Task.FromResult<long?>(null);
}
