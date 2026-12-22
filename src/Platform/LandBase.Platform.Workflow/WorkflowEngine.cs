using System.Data;
using System.Text.Json;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Authorization;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Workflow;

internal static class WorkflowSql
{
    /// <summary>The user submitted the request, holds or held a task on it, or delegated one (parameters @InstanceId, @UserId).</summary>
    public const string Participates = """
        SELECT COUNT(*) FROM wf.WorkflowInstance i
        WHERE i.Id = @InstanceId AND i.IsDeleted = 0
          AND (i.SubmittedBy = @UserId OR EXISTS (SELECT 1 FROM wf.WorkflowTask t
                                                  WHERE t.InstanceId = i.Id AND (t.AssigneeUserId = @UserId OR t.DelegatedFromUserId = @UserId)));
        """;
}

internal static class WfStatus
{
    public const string Pending = "PENDING";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Returned = "RETURNED";
    public const string Delegated = "DELEGATED";
    public const string Skipped = "SKIPPED";
    public const string Cancelled = "CANCELLED";
}

internal sealed record InstanceRow(long Id, long DefinitionId, string DocumentType, long DocumentId, string Title, decimal? Amount,
    long? LegalEntityId, string? ExcludedUserIdsJson, int CurrentStepNo, long SubmittedBy, string Status, bool AllowSelfApproval)
{
    /// <summary>The submitter and the people the module excludes (creator, subject of the document): the separation-of-duties set (05 §9).
    /// They approve only when the request allows self-approval (ADR-129) – see WorkflowEngine.Barred.</summary>
    public HashSet<long> Excluded()
    {
        var set = ExcludedUserIdsJson is null ? [] : JsonSerializer.Deserialize<HashSet<long>>(ExcludedUserIdsJson) ?? [];
        set.Add(SubmittedBy);
        return set;
    }
}

internal sealed record StepRow(long Id, int StepNo, string StepName, string ApprovalMode, string ApproverType, long? ApproverRoleId,
    long? ApproverUserId, decimal? MinAmount, int? SlaHours, bool AllowDelegate);

internal sealed record TaskRow(long Id, long InstanceId, long StepId, int StepNo, long AssigneeUserId, long? DelegatedFromUserId, DateTime? DueAt,
    string Status, byte[] RowVersion);

/// <summary>
/// Shared approval engine (03 §4, ported from ConBase M17): sequential steps, parallel approvers in a step (ANY / ALL), amount thresholds,
/// delegation, return for revision, rejection, SLA due dates, append-only history.
/// Invariants enforced here and not configurable by a tenant:
///  • an approver holds the document type's approve permission on the document's legal entity – when the task is created and when acting
///    (a revoked role stops a pending approval); approve permissions are human-only, so no AI / system identity ever approves;
///  • one person approves at most one level of the same request (four eyes per level);
///  • no definition configured ⇒ the document cannot be submitted (WF_NOT_CONFIGURED) – there is no default approver.
/// Configurable, and only this (owner's decision 22/12/2026, ADR-129): the submitter and the people the module excludes (creator, subject of the
/// document) never approve (SoD, 05 §9) – unless the workflow definition the request started with allows self-approval
/// (wf.WorkflowDefinition.AllowSelfApproval, copied to the instance at submission). Never for a type whose
/// <see cref="WorkflowDocumentType.SelfApprovalPossible"/> is false (rights, administration, security), checked again here when acting.
/// Every approval by such a person is marked (wf.WorkflowHistory.IsSelfApproval, audit selfApproval = true) and the module is told
/// (<see cref="WorkflowOutcome.SelfApprovalAllowed"/>).
/// </summary>
public sealed class WorkflowEngine(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IPermissionDirectory directory,
    IUserDirectory users, IModuleRegistry registry, IEnumerable<IWorkflowDocumentHandler> handlers, INotificationSink notifications, IAuditLog audit,
    IClock clock, IOrgReportingLines org, IWorkflowWithdrawal withdrawal) : RepositoryBase(db), IWorkflowEngine
{
    private const string InstanceColumns = """
        Id, DefinitionId, DocumentType, DocumentId, Title, Amount, LegalEntityId, ExcludedUserIdsJson, CurrentStepNo, SubmittedBy, Status,
        AllowSelfApproval
        """;
    private const string TaskColumns = "Id, InstanceId, StepId, StepNo, AssigneeUserId, DelegatedFromUserId, DueAt, Status, RowVersion";

    public async Task<long> SubmitAsync(WorkflowSubmission s, CancellationToken ct = default)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("Workflow submission must run inside the document's transaction.");
        var type = DocumentType(s.DocumentType);
        _ = Handler(s.DocumentType);
        if (type.Variants.Count > 0 ? s.Variant is null || !type.Variants.Contains(s.Variant) : s.Variant is not null)
            throw new InvalidOperationException($"Variant '{s.Variant}' is not declared for document type {s.DocumentType}.");
        if (string.IsNullOrWhiteSpace(s.Title) || s.Title.Length > 300) throw new InvalidOperationException("Workflow title must be 1–300 characters.");

        if (await ScalarAsync<int>("""
                SELECT COUNT(*) FROM wf.WorkflowInstance WITH (UPDLOCK, HOLDLOCK)
                WHERE DocumentType = @DocumentType AND DocumentId = @DocumentId AND Status = 'PENDING' AND IsDeleted = 0;
                """, new { s.DocumentType, s.DocumentId }) > 0)
            throw new ConflictException("Chứng từ đang trong quá trình phê duyệt.", "WF_ALREADY_PENDING");

        var (definitionId, definitionAllowsSelf) = await SelectDefinitionAsync(type, s);
        var allowSelf = definitionAllowsSelf && type.SelfApprovalPossible;   // ADR-129: snapshot; the definition may change later
        var excluded = (s.ExcludedApproverIds ?? []).Where(x => x != me.UserId).Distinct().Order().ToList();
        var now = clock.UtcNow;
        var instanceId = await ScalarAsync<long>("""
            INSERT wf.WorkflowInstance (TenantId, DefinitionId, DocumentType, DocumentId, DocumentNo, Title, Amount, LegalEntityId, Variant,
                ExcludedUserIdsJson, CurrentStepNo, SubmittedBy, SubmittedAt, Status, AllowSelfApproval, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@TenantId, @DefinitionId, @DocumentType, @DocumentId, @DocumentNo, @Title, @Amount, @LegalEntityId, @Variant, @Excluded, 0,
                @UserId, @Now, 'PENDING', @allowSelf, @UserId);
            """, new
        {
            me.TenantId, DefinitionId = definitionId, s.DocumentType, s.DocumentId, s.DocumentNo, s.Title, s.Amount, s.LegalEntityId, s.Variant,
            Excluded = excluded.Count == 0 ? null : JsonSerializer.Serialize(excluded), me.UserId, Now = now, allowSelf,
        });
        await HistoryAsync(instanceId, null, "SUBMIT", null);
        var instance = await LoadInstanceAsync(instanceId, forUpdate: false);
        if (!await ActivateNextStepAsync(instance, type, await LoadStepsAsync(definitionId), 0, ct))
            throw new BusinessRuleException("WF_NO_APPLICABLE_STEP", "Không có bước duyệt nào áp dụng cho giá trị của chứng từ này.");
        await audit.WriteAsync("SUBMIT", "wf.WorkflowInstance", instanceId, null,
            new { s.DocumentType, s.DocumentId, s.Title, s.Amount, s.Variant, DefinitionId = definitionId, AllowSelfApproval = allowSelf }, s.LegalEntityId, ct);
        return instanceId;
    }

    public Task<long?> FindMyPendingTaskAsync(string documentType, long documentId, CancellationToken ct = default) =>
        FirstAsync<long?>("""
            SELECT TOP (1) t.Id FROM wf.WorkflowTask t JOIN wf.WorkflowInstance i ON i.Id = t.InstanceId
            WHERE i.DocumentType = @documentType AND i.DocumentId = @documentId AND i.Status = 'PENDING' AND i.IsDeleted = 0
              AND t.Status = 'PENDING' AND t.AssigneeUserId = @UserId
            ORDER BY t.Id;
            """, new { documentType, documentId, me.UserId });

    public async Task<long> ActAsync(long taskId, WorkflowActRequest req, CancellationToken ct = default)
    {
        var action = (req.Action ?? "").Trim().ToUpperInvariant();
        if (!WorkflowActions.All.Contains(action)) throw ValidationException.For("action", "Hành động phải là APPROVE, REJECT, RETURN hoặc DELEGATE.");
        var comment = string.IsNullOrWhiteSpace(req.Comment) ? null : req.Comment.Trim();
        if (comment is { Length: > 2000 }) throw ValidationException.For("comment", "Tối đa 2000 ký tự.");
        if (action is WorkflowActions.Reject or WorkflowActions.Return && comment is null)
            throw ValidationException.For("comment", "Phải nêu lý do khi từ chối hoặc trả lại.");

        return await Db.InTransactionAsync(async () =>
        {
            var head = await FirstAsync<(long InstanceId, long AssigneeUserId)?>(
                "SELECT InstanceId, AssigneeUserId FROM wf.WorkflowTask WHERE Id = @taskId", new { taskId });
            // Someone else's task does not exist for the caller (no existence leak).
            if (head is null || head.Value.AssigneeUserId != me.UserId) throw new NotFoundException("Nhiệm vụ phê duyệt", taskId);

            // Lock order: instance, then task – parallel approvers of one step are serialised on the instance.
            var instance = await LoadInstanceAsync(head.Value.InstanceId, forUpdate: true);
            var task = (await FirstAsync<TaskRow>($"SELECT {TaskColumns} FROM wf.WorkflowTask WITH (UPDLOCK) WHERE Id = @taskId", new { taskId }))!;
            if (task.Status != WfStatus.Pending || instance.Status != WfStatus.Pending)
                throw new ConflictException("Nhiệm vụ đã được xử lý hoặc phiên duyệt đã kết thúc.", "WF_TASK_CLOSED");
            if (req.RowVersion is not null && req.RowVersion != Convert.ToBase64String(task.RowVersion))
                throw new ConflictException("Nhiệm vụ đã thay đổi, vui lòng tải lại.");
            var type = DocumentType(instance.DocumentType);
            if (Barred(instance, type).Contains(me.UserId))
                throw new BusinessRuleException("SELF_APPROVAL_FORBIDDEN", "Người trình hoặc người liên quan đến chứng từ không được tự duyệt (SoD).");
            // ADR-129: the submitter / an excluded person acting on a request that allows it – marked in the history and the audit log.
            var selfApproval = action == WorkflowActions.Approve && instance.Excluded().Contains(me.UserId);
            permissions.Ensure(type.ApprovePermission); // functional permission, human-only, step-up
            if (!(await directory.UsersHoldingAsync(type.ApprovePermission, instance.LegalEntityId, [me.UserId], ct)).Contains(me.UserId))
                throw new ForbiddenException("Bạn không còn quyền duyệt chứng từ này trên pháp nhân của nó.");
            if (action == WorkflowActions.Return && !type.SupportsReturn)
                throw new BusinessRuleException("INVALID_TRANSITION", "Loại chứng từ này không hỗ trợ trả lại; hãy duyệt hoặc từ chối.");

            var steps = await LoadStepsAsync(instance.DefinitionId);
            var step = steps.Single(x => x.Id == task.StepId);
            var now = clock.UtcNow;
            switch (action)
            {
                case WorkflowActions.Delegate:
                    await DelegateTaskAsync(instance, type, step, task, req.DelegateToUserId, comment, now, ct);
                    break;

                case WorkflowActions.Approve:
                    await CloseTaskAsync(task.Id, WfStatus.Approved, comment, now);
                    await HistoryAsync(instance.Id, task.Id, "APPROVE", comment, selfApproval);
                    var siblings = (await QueryAsync<long>("""
                        SELECT Id FROM wf.WorkflowTask WHERE InstanceId = @InstanceId AND StepNo = @StepNo AND Status = 'PENDING' AND Id <> @Id;
                        """, new { task.InstanceId, task.StepNo, task.Id })).ToList();
                    if (step.ApprovalMode == "ALL" && siblings.Count > 0) break; // the other parallel approvers still have to approve
                    foreach (var sid in siblings) await CloseTaskAsync(sid, WfStatus.Skipped, null, now);
                    if (!await ActivateNextStepAsync(instance, type, steps, task.StepNo, ct))
                        await FinishAsync(instance, WfStatus.Approved, comment, now, ct);
                    break;

                default: // REJECT, RETURN
                    var final = action == WorkflowActions.Reject ? WfStatus.Rejected : WfStatus.Returned;
                    await CloseTaskAsync(task.Id, final, comment, now);
                    await HistoryAsync(instance.Id, task.Id, action, comment);
                    await FinishAsync(instance, final, comment, now, ct);
                    break;
            }
            await audit.WriteAsync(action, "wf.WorkflowTask", task.Id, new { task.Status, task.AssigneeUserId },
                new { action, comment, req.DelegateToUserId, instance.DocumentType, instance.DocumentId, selfApproval }, instance.LegalEntityId, ct);
            return instance.Id;
        }, IsolationLevel.ReadCommitted, ct);
    }

    /// <summary>
    /// ADR-068: an administrator moves a pending approval task to another approver when it is stuck (approver away or gone).
    /// The administrator never approves through this: they cannot take the task themselves, the new approver must hold the document
    /// type's approve permission on its legal entity, must not be the submitter / an excluded person / already an approver of the request,
    /// and a reason is required. The original task closes as DELEGATED; history REASSIGN; audited; the new approver is notified.
    /// </summary>
    public async Task<long> ReassignTaskAsync(long taskId, long toUserId, string? reason, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.WorkflowInstanceAdmin);
        var why = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (why is null) throw ValidationException.For("reason", "Phải nêu lý do chuyển người duyệt.");
        if (why.Length > 2000) throw ValidationException.For("reason", "Tối đa 2000 ký tự.");
        if (toUserId == me.UserId)
            throw new BusinessRuleException("WF_REASSIGN_TO_SELF", "Quản trị viên không tự nhận nhiệm vụ duyệt (SoD).");
        return await Db.InTransactionAsync(async () =>
        {
            var instanceId = await FirstAsync<long?>("SELECT InstanceId FROM wf.WorkflowTask WHERE Id = @taskId", new { taskId })
                ?? throw new NotFoundException("Nhiệm vụ phê duyệt", taskId);
            var instance = await LoadInstanceAsync(instanceId, forUpdate: true);
            // wf.instance.admin is tenant-wide (like wf.definition.manage): the safeguard is on the receiver, who must hold the approve
            // permission on the document's legal entity.
            var task = (await FirstAsync<TaskRow>($"SELECT {TaskColumns} FROM wf.WorkflowTask WITH (UPDLOCK) WHERE Id = @taskId", new { taskId }))!;
            if (task.Status != WfStatus.Pending || instance.Status != WfStatus.Pending)
                throw new ConflictException("Nhiệm vụ đã được xử lý hoặc phiên duyệt đã kết thúc.", "WF_TASK_CLOSED");
            var type = DocumentType(instance.DocumentType);
            if (toUserId == task.AssigneeUserId || Barred(instance, type).Contains(toUserId))
                throw ValidationException.For("toUserId", "Người nhận không hợp lệ (không được là người đang giữ, người trình hoặc người liên quan).");
            if (!(await directory.UsersHoldingAsync(type.ApprovePermission, instance.LegalEntityId, [toUserId], ct)).Contains(toUserId))
                throw ValidationException.For("toUserId", $"Người nhận phải có quyền {type.ApprovePermission} trên pháp nhân của chứng từ.");
            if (await ScalarAsync<int>("""
                    SELECT COUNT(*) FROM wf.WorkflowTask WHERE InstanceId = @InstanceId AND AssigneeUserId = @toUserId AND Status IN ('PENDING', 'APPROVED');
                    """, new { task.InstanceId, toUserId }) > 0)
                throw ValidationException.For("toUserId", "Người nhận đã là người duyệt của yêu cầu này.");
            var step = (await LoadStepsAsync(instance.DefinitionId)).Single(x => x.Id == task.StepId);
            var now = clock.UtcNow;
            await CloseTaskAsync(task.Id, WfStatus.Delegated, why, now);
            var newId = await InsertTaskAsync(instance.Id, step, toUserId, task.AssigneeUserId, task.DueAt);
            await HistoryAsync(instance.Id, task.Id, "REASSIGN", why);
            await notifications.NotifyAsync([toUserId], "APPROVAL", $"Được giao phê duyệt: {instance.Title}", why, "wf.WorkflowTask", newId, ct);
            await notifications.NotifyAsync([task.AssigneeUserId], "APPROVAL", $"Nhiệm vụ duyệt đã được chuyển cho người khác: {instance.Title}", why,
                "wf.WorkflowInstance", instance.Id, ct);
            await audit.WriteAsync("REASSIGN", "wf.WorkflowTask", task.Id, new { task.AssigneeUserId }, new { toUserId, newTaskId = newId, reason = why,
                instance.DocumentType, instance.DocumentId }, instance.LegalEntityId, ct);
            return newId;
        }, IsolationLevel.ReadCommitted, ct);
    }

    /// <summary>The submitter withdraws a pending request; the owning module is told (it usually moves the document back to draft).</summary>
    public async Task CancelAsync(long instanceId, string? comment, CancellationToken ct = default)
    {
        await Db.InTransactionAsync(async () =>
        {
            var instance = await TryLoadInstanceAsync(instanceId, forUpdate: true) ?? throw new NotFoundException("Phiên phê duyệt", instanceId);
            if (instance.SubmittedBy != me.UserId)
            {
                if (!await ParticipatesAsync(instanceId)) throw new NotFoundException("Phiên phê duyệt", instanceId);
                throw new ForbiddenException("Chỉ người trình mới được rút yêu cầu phê duyệt.");
            }
            if (instance.Status != WfStatus.Pending) throw new BusinessRuleException("INVALID_TRANSITION", "Phiên phê duyệt đã kết thúc.");
            await CancelOpenTasksAsync(instanceId);
            await SetInstanceStatusAsync(instanceId, WfStatus.Cancelled, clock.UtcNow);
            await HistoryAsync(instanceId, null, "CANCEL", comment);
            await Handler(instance.DocumentType).OnCancelledAsync(Outcome(instance, WfStatus.Cancelled, comment), ct);
            await audit.WriteAsync("CANCEL", "wf.WorkflowInstance", instanceId, new { instance.Status }, new { Status = WfStatus.Cancelled, comment },
                instance.LegalEntityId, ct);
        }, IsolationLevel.ReadCommitted, ct);
    }

    public Task WithdrawAsync(string documentType, long documentId, string reason, CancellationToken ct = default) =>
        withdrawal.WithdrawAsync(documentType, documentId, reason, ct);

    private async Task<bool> ParticipatesAsync(long instanceId) =>
        await ScalarAsync<int>(WorkflowSql.Participates, new { InstanceId = instanceId, me.UserId }) > 0;

    // ------------------------------------------------------------------------------------------------------------ internals

    private async Task<(long Id, bool AllowSelfApproval)> SelectDefinitionAsync(WorkflowDocumentType type, WorkflowSubmission s)
    {
        var candidates = (await QueryAsync<(long Id, long? LegalEntityId, string? Variant, int Priority, bool AllowSelfApproval)>("""
            SELECT Id, LegalEntityId, Variant, Priority, AllowSelfApproval FROM wf.WorkflowDefinition
            WHERE DocumentType = @DocumentType AND IsActive = 1 AND IsDeleted = 0
              AND (Variant IS NULL OR Variant = @Variant)
              AND (LegalEntityId IS NULL OR LegalEntityId = @LegalEntityId)
              AND (MinAmount IS NULL OR (@Amount IS NOT NULL AND @Amount >= MinAmount))
              AND (MaxAmount IS NULL OR (@Amount IS NOT NULL AND @Amount <= MaxAmount));
            """, new { s.DocumentType, s.Variant, s.LegalEntityId, s.Amount })).ToList();
        if (candidates.Count == 0)
            throw new BusinessRuleException("WF_NOT_CONFIGURED",
                $"Chưa cấu hình chuỗi phê duyệt cho loại chứng từ '{type.Name}'" + (s.Variant is null ? "" : $" ({s.Variant})") +
                " ở phạm vi này. Người quản trị cần khai báo định nghĩa workflow trước khi trình duyệt.");
        var ranked = candidates.OrderByDescending(Rank).ToList();
        if (ranked.Count > 1 && Rank(ranked[0]) == Rank(ranked[1]))
            throw new BusinessRuleException("WF_DEFINITION_AMBIGUOUS",
                "Có nhiều định nghĩa workflow cùng mức ưu tiên áp dụng cho chứng từ này; người quản trị cần phân biệt bằng độ ưu tiên hoặc phạm vi.");
        return (ranked[0].Id, ranked[0].AllowSelfApproval);

        static (int, int, int) Rank((long Id, long? LegalEntityId, string? Variant, int Priority, bool AllowSelfApproval) c) =>
            (c.LegalEntityId is null ? 0 : 1, c.Variant is null ? 0 : 1, c.Priority);
    }

    /// <summary>Creates the tasks of the first applicable step after <paramref name="afterStepNo"/>; false when there is none.</summary>
    private async Task<bool> ActivateNextStepAsync(InstanceRow instance, WorkflowDocumentType type, IReadOnlyList<StepRow> steps, int afterStepNo,
        CancellationToken ct)
    {
        // Four eyes per level: whoever already approved a level of this request does not approve another one (also with self-approval).
        var excluded = Barred(instance, type);
        foreach (var a in await QueryAsync<long>("SELECT AssigneeUserId FROM wf.WorkflowTask WHERE InstanceId = @Id AND Status = 'APPROVED'",
                     new { instance.Id }))
            excluded.Add(a);
        var today = clock.BusinessToday;

        foreach (var step in steps.Where(x => x.StepNo > afterStepNo).OrderBy(x => x.StepNo))
        {
            if (step.MinAmount is { } min && (instance.Amount ?? 0) < min) continue;

            var candidates = await StepCandidatesAsync(step, instance, today, ct);
            var holders = await directory.UsersHoldingAsync(type.ApprovePermission, instance.LegalEntityId, candidates, ct);
            var approvers = candidates.Where(holders.Contains).Where(u => !excluded.Contains(u)).ToList();
            if (approvers.Count == 0)
                throw new BusinessRuleException("WF_NO_APPROVER",
                    $"Bước '{step.StepName}' không có người duyệt hợp lệ: cần người dùng nội bộ đang hoạt động có quyền {type.ApprovePermission} " +
                    "trên pháp nhân của chứng từ và khác người trình / người liên quan.");

            var due = step.SlaHours is { } h ? clock.UtcNow.AddHours(h) : (DateTime?)null;
            var assigned = new HashSet<long>();
            foreach (var original in approvers)
            {
                var assignee = original;
                long? from = null;
                var delegateId = await FirstAsync<long?>("""
                    SELECT TOP (1) ToUserId FROM wf.ApprovalDelegation
                    WHERE FromUserId = @original AND Status = 'ACTIVE' AND IsDeleted = 0 AND StartDate <= @today AND EndDate >= @today
                      AND (DocumentType IS NULL OR DocumentType = @DocumentType)
                    ORDER BY CASE WHEN DocumentType IS NULL THEN 1 ELSE 0 END, Id DESC;
                    """, new { original, today, instance.DocumentType });
                // A delegate is used only if they could approve themselves; otherwise the task stays with the original approver.
                if (delegateId is { } d && !excluded.Contains(d) && !approvers.Contains(d)
                    && (await directory.UsersHoldingAsync(type.ApprovePermission, instance.LegalEntityId, [d], ct)).Contains(d))
                {
                    assignee = d;
                    from = original;
                }
                if (!assigned.Add(assignee)) continue;
                await InsertTaskAsync(instance.Id, step, assignee, from, due);
            }
            await ExecAsync("UPDATE wf.WorkflowInstance SET CurrentStepNo = @StepNo, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @Id",
                new { step.StepNo, instance.Id, me.UserId });
            await notifications.NotifyAsync(assigned, "APPROVAL", $"Chờ phê duyệt: {instance.Title}", step.StepName, "wf.WorkflowInstance", instance.Id, ct);
            return true;
        }
        return false;
    }

    private async Task<IReadOnlyList<long>> StepCandidatesAsync(StepRow step, InstanceRow instance, DateOnly today, CancellationToken ct)
    {
        var legalEntityId = instance.LegalEntityId;
        switch (step.ApproverType)
        {
            case "ROLE":
                // Members of this role whose assignment of this role covers the document's legal entity.
                var rows = await QueryAsync<(long UserId, string ScopeJson)>("""
                    SELECT UserId, ScopeJson FROM core.RoleAssignment
                    WHERE RoleId = @RoleId AND IsDeleted = 0 AND Status = 'ACTIVE'
                      AND (ValidFrom IS NULL OR ValidFrom <= @today) AND (ValidTo IS NULL OR ValidTo >= @today);
                    """, new { RoleId = step.ApproverRoleId, today });
                return rows.Where(r => ScopeDocument.Parse(r.ScopeJson).CoversWholeLegalEntity(legalEntityId)).Select(r => r.UserId).Distinct().ToList();
            case "USER":
                return [step.ApproverUserId!.Value];
            case "TENANT_ADMIN":
                return await users.ListTenantAdminsAsync(ct);
            // Reporting lines of the submitter (M02 HR, ADR-074) – resolved when the step starts; the person still has to qualify below.
            case "DEPARTMENT_HEAD":
                return await org.DepartmentHeadOfAsync(instance.SubmittedBy, ct) is { } head ? [head] : [];
            case "DIRECT_MANAGER":
                return await org.DirectManagerOfAsync(instance.SubmittedBy, ct) is { } manager ? [manager] : [];
            default:
                throw new InvalidOperationException($"Unknown approver type {step.ApproverType}.");
        }
    }

    private async Task DelegateTaskAsync(InstanceRow instance, WorkflowDocumentType type, StepRow step, TaskRow task, long? toUserId, string? comment,
        DateTime now, CancellationToken ct)
    {
        if (!step.AllowDelegate) throw new BusinessRuleException("WF_DELEGATE_NOT_ALLOWED", "Bước này không cho phép ủy quyền.");
        if (toUserId is not { } to || to == me.UserId || Barred(instance, type).Contains(to))
            throw ValidationException.For("delegateToUserId", "Người nhận ủy quyền không hợp lệ (không được là chính mình, người trình hoặc người liên quan).");
        if (!(await directory.UsersHoldingAsync(type.ApprovePermission, instance.LegalEntityId, [to], ct)).Contains(to))
            throw ValidationException.For("delegateToUserId", $"Người nhận phải có quyền {type.ApprovePermission} trên pháp nhân của chứng từ.");
        if (await ScalarAsync<int>("""
                SELECT COUNT(*) FROM wf.WorkflowTask WHERE InstanceId = @InstanceId AND AssigneeUserId = @to AND Status IN ('PENDING', 'APPROVED');
                """, new { task.InstanceId, to }) > 0)
            throw ValidationException.For("delegateToUserId", "Người nhận đã là người duyệt của yêu cầu này.");
        await CloseTaskAsync(task.Id, WfStatus.Delegated, comment, now);
        var newId = await InsertTaskAsync(instance.Id, step, to, me.UserId, task.DueAt);
        await HistoryAsync(instance.Id, task.Id, "DELEGATE", comment);
        await notifications.NotifyAsync([to], "APPROVAL", $"Được ủy quyền phê duyệt: {instance.Title}", comment, "wf.WorkflowTask", newId, ct);
    }

    private async Task FinishAsync(InstanceRow instance, string status, string? comment, DateTime now, CancellationToken ct)
    {
        await CancelOpenTasksAsync(instance.Id);
        await SetInstanceStatusAsync(instance.Id, status, now);
        if (status == WfStatus.Approved) await HistoryAsync(instance.Id, null, "COMPLETE", null);
        var outcome = Outcome(instance, status, comment);
        var handler = Handler(instance.DocumentType);
        switch (status)
        {
            case WfStatus.Approved: await handler.OnApprovedAsync(outcome, ct); break;
            case WfStatus.Rejected: await handler.OnRejectedAsync(outcome, ct); break;
            default: await handler.OnReturnedAsync(outcome, ct); break;
        }
        var title = status switch
        {
            WfStatus.Approved => $"Đã phê duyệt: {instance.Title}",
            WfStatus.Rejected => $"Bị từ chối: {instance.Title}",
            _ => $"Bị trả lại để bổ sung: {instance.Title}",
        };
        await notifications.NotifyAsync([instance.SubmittedBy], "APPROVAL", title, comment, "wf.WorkflowInstance", instance.Id, ct);
    }

    private WorkflowOutcome Outcome(InstanceRow i, string status, string? comment) =>
        new(i.Id, i.DocumentType, i.DocumentId, status, i.SubmittedBy, me.UserId, comment, SelfApprovalAllowed(i, DocumentType(i.DocumentType)));

    /// <summary>ADR-129: the request allows self-approval – its snapshot says so and the type permits it (checked again, defence in depth).</summary>
    private static bool SelfApprovalAllowed(InstanceRow i, WorkflowDocumentType type) => i.AllowSelfApproval && type.SelfApprovalPossible;

    /// <summary>Who may not approve this request: the separation-of-duties set, or nobody when the request allows self-approval.</summary>
    private static HashSet<long> Barred(InstanceRow i, WorkflowDocumentType type) => SelfApprovalAllowed(i, type) ? [] : i.Excluded();

    private Task<long> InsertTaskAsync(long instanceId, StepRow step, long assignee, long? delegatedFrom, DateTime? due) =>
        ScalarAsync<long>("""
            INSERT wf.WorkflowTask (TenantId, InstanceId, StepId, StepNo, AssigneeUserId, DelegatedFromUserId, DueAt, Status, CreatedBy)
            OUTPUT inserted.Id VALUES (@TenantId, @instanceId, @StepId, @StepNo, @assignee, @delegatedFrom, @due, 'PENDING', @UserId);
            """, new { me.TenantId, instanceId, StepId = step.Id, step.StepNo, assignee, delegatedFrom, due, me.UserId });

    private Task CloseTaskAsync(long taskId, string status, string? comment, DateTime now) =>
        ExecAsync("""
            UPDATE wf.WorkflowTask SET Status = @status, Comment = @comment, ActedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE Id = @taskId AND Status = 'PENDING';
            """, new { taskId, status, comment, now, me.UserId });

    private Task CancelOpenTasksAsync(long instanceId) =>
        ExecAsync("""
            UPDATE wf.WorkflowTask SET Status = 'CANCELLED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE InstanceId = @instanceId AND Status = 'PENDING';
            """, new { instanceId, me.UserId });

    private Task SetInstanceStatusAsync(long instanceId, string status, DateTime now) =>
        ExecAsync("""
            UPDATE wf.WorkflowInstance SET Status = @status, CompletedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE Id = @instanceId AND Status = 'PENDING';
            """, new { instanceId, status, now, me.UserId });

    private Task HistoryAsync(long instanceId, long? taskId, string action, string? comment, bool selfApproval = false) =>
        ExecAsync("""
            INSERT wf.WorkflowHistory (TenantId, InstanceId, TaskId, Action, ActorUserId, Comment, IsSelfApproval)
            VALUES (@TenantId, @instanceId, @taskId, @action, @UserId, @comment, @selfApproval);
            """, new { me.TenantId, instanceId, taskId, action, me.UserId, comment, selfApproval });

    private async Task<InstanceRow> LoadInstanceAsync(long id, bool forUpdate) =>
        await TryLoadInstanceAsync(id, forUpdate) ?? throw new NotFoundException("Phiên phê duyệt", id);

    private Task<InstanceRow?> TryLoadInstanceAsync(long id, bool forUpdate) =>
        FirstAsync<InstanceRow>($"SELECT {InstanceColumns} FROM wf.WorkflowInstance {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE Id = @id AND IsDeleted = 0",
            new { id });

    private async Task<IReadOnlyList<StepRow>> LoadStepsAsync(long definitionId) =>
        (await QueryAsync<StepRow>("""
            SELECT Id, StepNo, StepName, ApprovalMode, ApproverType, ApproverRoleId, ApproverUserId, MinAmount, SlaHours, AllowDelegate
            FROM wf.WorkflowStep WHERE DefinitionId = @definitionId ORDER BY StepNo;
            """, new { definitionId })).ToList();

    private WorkflowDocumentType DocumentType(string code) =>
        registry.WorkflowDocumentTypes.FirstOrDefault(t => t.Code == code)
        ?? throw new InvalidOperationException($"Workflow document type {code} is not registered.");

    private IWorkflowDocumentHandler Handler(string code) =>
        handlers.SingleOrDefault(h => h.DocumentType == code)
        ?? throw new InvalidOperationException($"No workflow handler is registered for document type {code}.");
}
