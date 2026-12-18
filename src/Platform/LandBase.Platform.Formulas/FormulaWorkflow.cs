using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Formulas;

/// <summary>
/// Effect of workflow FORMULA_VERSION (inside the engine's transaction; a throw rolls the decision back). On approval the version is compiled again
/// against the dictionary and checked for reference cycles among approved formulas; an older approved open-ended version of the same scope that
/// starts earlier is closed the day before; any other overlap is refused (FORMULA_VERSION_OVERLAP). Reject / return / withdraw ⇒ back to DRAFT
/// with the note. Approver ≠ author / submitter is enforced by the engine (excluded approvers), the service and a CHECK.
/// </summary>
public sealed class FormulaWorkflow(IDbSession db, IDataContextAccessor ctx, IAuditLog audit, FormulaStore store) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public static WorkflowDocumentType Registration =>
        new(FormulaAdministration.DocumentType, "Phiên bản công thức tính", "PL", PlatformPermissions.FormulaApprove, FormulaGroups.Codes);

    public string DocumentType => FormulaAdministration.DocumentType;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var v = await store.VersionAsync(o.DocumentId, lockRow: true) ?? throw new NotFoundException("Phiên bản công thức", o.DocumentId);
        if (v.Status != "PENDING") throw new BusinessRuleException("INVALID_TRANSITION", "Phiên bản không ở trạng thái chờ duyệt.");
        if (v.CreatedBy == o.ActorUserId || v.SubmittedBy == o.ActorUserId)
            throw new BusinessRuleException("SELF_APPROVAL_FORBIDDEN", "Người duyệt phải khác người lập / người trình công thức (bốn mắt).");
        var (env, _) = await store.EnvironmentAsync(activeOnly: false);
        var compiled = FormulaStore.CompileOrThrow(v, env);
        await store.EnsureNoCycleAsync(v.FormulaCode, FormulaStore.References(compiled), approvedOnly: true);

        await Db.Connection.ExecuteAsync("""
            DECLARE @r int;
            EXEC @r = sys.sp_getapplock @Resource = @Res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
            IF @r < 0 THROW 51002, 'FORMULA_LOCK_TIMEOUT', 1;
            """, new { Res = $"formula:{ctx.Current.TenantId}:{v.FormulaId}" }, Db.Transaction);
        var approved = await QueryAsync<(long Id, int VersionNo, long? ScopeLegalEntityId, long? ScopeProjectId, DateOnly EffectiveFrom, DateOnly? EffectiveTo)>("""
            SELECT Id, VersionNo, ScopeLegalEntityId, ScopeProjectId, EffectiveFrom, EffectiveTo FROM core.FormulaVersion WITH (UPDLOCK, HOLDLOCK)
            WHERE FormulaId = @FormulaId AND Status = 'APPROVED' AND IsDeleted = 0 AND Id <> @Id;
            """, new { v.FormulaId, v.Id });
        foreach (var other in approved.Where(x => x.ScopeLegalEntityId == v.ScopeLegalEntityId && x.ScopeProjectId == v.ScopeProjectId))
        {
            var overlaps = other.EffectiveFrom <= (v.EffectiveTo ?? DateOnly.MaxValue) && v.EffectiveFrom <= (other.EffectiveTo ?? DateOnly.MaxValue);
            if (!overlaps) continue;
            if (other.EffectiveTo is null && other.EffectiveFrom < v.EffectiveFrom)
            {
                await ExecAsync("UPDATE core.FormulaVersion SET EffectiveTo = @To, UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME() WHERE Id = @Id;",
                    new { other.Id, To = v.EffectiveFrom.AddDays(-1), UserId = o.ActorUserId });
                await audit.WriteAsync("CLOSE", "core.FormulaVersion", other.Id, new { EffectiveTo = (DateOnly?)null },
                    new { EffectiveTo = v.EffectiveFrom.AddDays(-1), ClosedByVersionId = v.Id }, v.ScopeLegalEntityId, ct);
                continue;
            }
            throw new ConflictException(
                $"Phiên bản {other.VersionNo} cùng phạm vi có hiệu lực từ {other.EffectiveFrom:dd/MM/yyyy}" +
                (other.EffectiveTo is { } t ? $" đến {t:dd/MM/yyyy}" : "") + "; hãy cho hết hiệu lực phiên bản đó trước.", "FORMULA_VERSION_OVERLAP");
        }
        await ExecAsync("""
            UPDATE core.FormulaVersion SET Status = 'APPROVED', ApprovedBy = @UserId, ApprovedAt = SYSUTCDATETIME(), UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME()
            WHERE Id = @Id AND Status = 'PENDING';
            """, new { v.Id, UserId = o.ActorUserId });
        await audit.WriteAsync("APPROVE", "core.FormulaVersion", v.Id, new { v.Status }, new { Status = "APPROVED", WorkflowInstanceId = o.InstanceId },
            v.ScopeLegalEntityId, ct);
    }

    public Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => BackToDraftAsync(o, "REJECT", "Từ chối: ", ct);
    public Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => BackToDraftAsync(o, "RETURN", "Trả lại: ", ct);
    public Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => BackToDraftAsync(o, "WITHDRAW", "Rút lại", ct);

    private async Task BackToDraftAsync(WorkflowOutcome o, string action, string prefix, CancellationToken ct)
    {
        var note = (prefix + (o.Comment ?? "")).Trim();
        if (note.Length > 1000) note = note[..1000];
        if (await ExecAsync("""
                UPDATE core.FormulaVersion SET Status = 'DRAFT', ReturnNote = @note, UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME()
                WHERE Id = @DocumentId AND Status = 'PENDING' AND IsDeleted = 0;
                """, new { note, UserId = o.ActorUserId, o.DocumentId }) == 0)
            throw new BusinessRuleException("INVALID_TRANSITION", "Phiên bản không ở trạng thái chờ duyệt.");
        await audit.WriteAsync(action, "core.FormulaVersion", o.DocumentId, new { Status = "PENDING" }, new { Status = "DRAFT", o.Comment,
            WorkflowInstanceId = o.InstanceId }, null, ct);
    }
}
