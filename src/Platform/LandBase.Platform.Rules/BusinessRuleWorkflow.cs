using System.Data;
using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Rules;

/// <summary>
/// Effect of workflow BUSINESS_RULE on core.BusinessRuleVersion (runs inside the engine's transaction; a throw rolls the decision back).
/// Approved: an older approved open-ended version of the same scope starting earlier is closed the day before; any other overlap is refused
/// (RULE_VERSION_OVERLAP) – the person must retire or close the older version explicitly. ApprovedBy = the person who made the final decision;
/// the CHECK ApprovedBy &lt;&gt; CreatedBy and the immutability trigger (V101) still guard the table.
/// </summary>
public sealed class BusinessRuleWorkflow(IDbSession db, IDataContextAccessor ctx, IAuditLog audit) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string DocumentType = "BUSINESS_RULE";
    public static readonly IReadOnlyList<string> Categories = ["LEGAL", "TAX", "ACCOUNTING", "SALES", "COLLECTION", "CRM", "HANDOVER", "PROPERTY", "SYSTEM"];

    string IWorkflowDocumentHandler.DocumentType => DocumentType;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var v = await FirstAsync<RuleVersionRow>("""
            SELECT v.Id, v.DefinitionId, d.RuleCode, v.ScopeLegalEntityId, v.ScopeProjectId, v.ScopePropertyTypeId, v.ScopeTransactionKind,
                   v.ValueJson, v.LegalReference, v.VersionNo, v.EffectiveFrom, v.EffectiveTo, v.Status
            FROM core.BusinessRuleVersion v WITH (UPDLOCK) JOIN core.BusinessRuleDefinition d ON d.Id = v.DefinitionId
            WHERE v.Id = @DocumentId AND v.IsDeleted = 0;
            """, new { o.DocumentId }) ?? throw new NotFoundException("Phiên bản quy tắc", o.DocumentId);
        if (v.Status != RuleStatus.PendingApproval) throw new BusinessRuleException("INVALID_TRANSITION", "Phiên bản không ở trạng thái chờ duyệt.");
        await RuleAdministration.EnsureSimulatedAsync(Db, v.RuleCode, v.Id);   // LD-060: never activated unsimulated

        await RuleLocks.AcquireAsync(Db, ctx.Current.TenantId, v.DefinitionId,
            new RuleScope(v.ScopeLegalEntityId, v.ScopeProjectId, v.ScopePropertyTypeId, v.ScopeTransactionKind));
        var approved = (await QueryAsync<RuleVersionRow>("""
            SELECT v.Id, v.DefinitionId, d.RuleCode, v.ScopeLegalEntityId, v.ScopeProjectId, v.ScopePropertyTypeId, v.ScopeTransactionKind,
                   v.ValueJson, v.LegalReference, v.VersionNo, v.EffectiveFrom, v.EffectiveTo, v.Status
            FROM core.BusinessRuleVersion v WITH (UPDLOCK, HOLDLOCK)
            JOIN core.BusinessRuleDefinition d ON d.Id = v.DefinitionId
            WHERE v.DefinitionId = @DefinitionId AND v.Status = 'APPROVED' AND v.IsDeleted = 0 AND v.Id <> @Id;
            """, new { v.DefinitionId, v.Id })).ToList();

        foreach (var other in approved.Where(x => RuleResolver.SameScope(x, v)))
        {
            if (!RuleResolver.Overlaps(other.EffectiveFrom, other.EffectiveTo, v.EffectiveFrom, v.EffectiveTo)) continue;
            if (other.EffectiveTo is null && other.EffectiveFrom < v.EffectiveFrom)
            {
                await ExecAsync("""
                    UPDATE core.BusinessRuleVersion SET EffectiveTo = @To, UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME() WHERE Id = @Id;
                    """, new { other.Id, To = v.EffectiveFrom.AddDays(-1), UserId = o.ActorUserId });
                continue;
            }
            throw new ConflictException(
                $"Phiên bản {other.VersionNo} cùng phạm vi đang có hiệu lực từ {other.EffectiveFrom:dd/MM/yyyy}" +
                (other.EffectiveTo is { } t ? $" đến {t:dd/MM/yyyy}" : "") + "; hãy đóng hoặc ngưng phiên bản đó trước.",
                "RULE_VERSION_OVERLAP");
        }

        await ExecAsync("""
            UPDATE core.BusinessRuleVersion SET Status = 'APPROVED', ApprovedBy = @UserId, ApprovedAt = SYSUTCDATETIME(),
                   UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME()
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { v.Id, UserId = o.ActorUserId });
        await audit.WriteAsync("APPROVE", "core.BusinessRuleVersion", v.Id, new { v.Status },
            new { Status = RuleStatus.Approved, WorkflowInstanceId = o.InstanceId }, v.ScopeLegalEntityId, ct);
    }

    public Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) =>
        SetAsync(o, "REJECT", RuleStatus.Rejected, "ChangeNote = LEFT(CONCAT(ChangeNote, N' | Từ chối: ', @Comment), 1000),", ct);

    public Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) =>
        SetAsync(o, "RETURN", RuleStatus.Draft, "ChangeNote = LEFT(CONCAT(ChangeNote, N' | Trả lại: ', @Comment), 1000),", ct);

    public Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "WITHDRAW", RuleStatus.Draft, "", ct);

    private async Task SetAsync(WorkflowOutcome o, string action, string status, string extra, CancellationToken ct)
    {
        if (await ExecAsync($"""
                UPDATE core.BusinessRuleVersion SET Status = @status, {extra} UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME()
                WHERE Id = @DocumentId AND Status = 'PENDING_APPROVAL' AND IsDeleted = 0;
                """, new { status, o.Comment, UserId = o.ActorUserId, o.DocumentId }) == 0)
            throw new BusinessRuleException("INVALID_TRANSITION", "Phiên bản không ở trạng thái chờ duyệt.");
        await audit.WriteAsync(action, "core.BusinessRuleVersion", o.DocumentId, new { Status = RuleStatus.PendingApproval },
            new { Status = status, o.Comment, WorkflowInstanceId = o.InstanceId }, null, ct);
    }
}

internal static class RuleLocks
{
    /// <summary>Serialises approvals per rule + scope so two concurrent approvals cannot create overlapping effective ranges.</summary>
    public static Task AcquireAsync(IDbSession db, long? tenantId, long definitionId, RuleScope s) =>
        db.Connection.ExecuteAsync("""
            DECLARE @r int;
            EXEC @r = sys.sp_getapplock @Resource = @Res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
            IF @r < 0 THROW 51002, 'RULE_LOCK_TIMEOUT', 1;
            """, new { Res = $"rule:{tenantId}:{definitionId}:{s.LegalEntityId}:{s.ProjectId}:{s.PropertyTypeId}:{s.TransactionKind}" }, db.Transaction);
}
