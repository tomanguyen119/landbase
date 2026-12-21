using System.Data;
using System.Text.Json;
using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Rules;

public sealed record CreateRuleVersionRequest(string RuleCode, RuleScope Scope, string ValueJson, DateOnly EffectiveFrom, DateOnly? EffectiveTo,
    string? LegalReference, string? ChangeNote);

/// <summary>
/// Maker-checker for rule values (ADR-005, 05 SoD #3): DRAFT → PENDING_APPROVAL (workflow BUSINESS_RULE) → APPROVED | REJECTED | back to DRAFT
/// (returned / withdrawn); APPROVED → RETIRED. The approval effect itself is applied by <see cref="BusinessRuleWorkflow"/> when the workflow ends.
/// The approver must differ from the creator (also a CHECK constraint); an approved version is immutable (trigger V101):
/// a change of value is a new version. Approval is serialised per rule + scope (sp_getapplock) so two concurrent approvals cannot
/// create overlapping effective ranges.
/// </summary>
/// <para>Rule sets of rule engine extension points (BRE.*, LD-060) are checked by <see cref="Engine.RuleEngineAdministration"/> when saved
/// (closed action set, valid conditions, no FORMULA() cycle) and cannot be submitted without a recorded simulation (RULE_NOT_SIMULATED).</para>
public sealed class RuleAdministration(IDbSession db, IDataContextAccessor ctx, IPermissionChecker permissions, IAuditLog audit,
    IWorkflowEngine workflow, Engine.RuleEngineAdministration? ruleEngine = null) : RepositoryBase(db)
{
    private sealed record VersionRow(long Id, long DefinitionId, string RuleCode, long? ScopeLegalEntityId, long? ScopeProjectId,
        long? ScopePropertyTypeId, string? ScopeTransactionKind, string ValueJson, string? LegalReference, int VersionNo, DateOnly EffectiveFrom,
        DateOnly? EffectiveTo, string Status, long? CreatedBy, long? SubmittedBy, string AllowedScopes, string Category);

    public async Task<long> CreateDraftAsync(CreateRuleVersionRequest req, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.RuleManage);
        var (tenantId, userId) = Actor();
        ValidateJson(req.ValueJson);
        if (req.EffectiveTo is { } to && to < req.EffectiveFrom) throw ValidationException.For("effectiveTo", "Ngày hết hiệu lực phải ≥ ngày hiệu lực.");

        var def = await FirstAsync<(long Id, string AllowedScopes, string ValueSchemaJson)?>(
            "SELECT Id, AllowedScopes, ValueSchemaJson FROM core.BusinessRuleDefinition WHERE RuleCode = @RuleCode", new { req.RuleCode })
            ?? throw new NotFoundException("BusinessRuleDefinition", req.RuleCode);
        EnsureScopeAllowed(def.AllowedScopes, req.Scope);
        RuleValueSchema.EnsureValid(def.ValueSchemaJson, req.ValueJson);
        if (req.RuleCode.StartsWith(ExtensionPoints.RuleCodePrefix, StringComparison.Ordinal))
        {
            var engineAdmin = ruleEngine ?? throw new InvalidOperationException("Rule engine administration is not available.");
            var point = engineAdmin.PointOfRule(req.RuleCode)
                        ?? throw new BusinessRuleException("RULE_NOT_EXTENSION_POINT", $"Điểm mở rộng của quy tắc {req.RuleCode} không còn được đăng ký.");
            await engineAdmin.ValidateAsync(point, req.ValueJson, ct);
        }

        return await Db.InTransactionAsync(async () =>
        {
            await AppLockAsync(def.Id, req.Scope);
            var nextNo = await ScalarAsync<int>("""
                SELECT ISNULL(MAX(VersionNo), 0) + 1 FROM core.BusinessRuleVersion WITH (UPDLOCK, HOLDLOCK)
                WHERE DefinitionId = @DefId
                  AND ((ScopeLegalEntityId IS NULL AND @LegalEntityId IS NULL) OR ScopeLegalEntityId = @LegalEntityId)
                  AND ((ScopeProjectId IS NULL AND @ProjectId IS NULL) OR ScopeProjectId = @ProjectId)
                  AND ((ScopePropertyTypeId IS NULL AND @PropertyTypeId IS NULL) OR ScopePropertyTypeId = @PropertyTypeId)
                  AND ((ScopeTransactionKind IS NULL AND @TransactionKind IS NULL) OR ScopeTransactionKind = @TransactionKind);
                """, new { DefId = def.Id, req.Scope.LegalEntityId, req.Scope.ProjectId, req.Scope.PropertyTypeId, req.Scope.TransactionKind });
            var id = await ScalarAsync<long>("""
                INSERT core.BusinessRuleVersion (TenantId, DefinitionId, ScopeLegalEntityId, ScopeProjectId, ScopePropertyTypeId,
                    ScopeTransactionKind, ValueJson, LegalReference, VersionNo, EffectiveFrom, EffectiveTo, Status, ChangeNote, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@TenantId, @DefId, @LegalEntityId, @ProjectId, @PropertyTypeId, @TransactionKind, @ValueJson, @LegalReference, @VersionNo,
                    @EffectiveFrom, @EffectiveTo, 'DRAFT', @ChangeNote, @UserId);
                """, new
            {
                TenantId = tenantId, DefId = def.Id, req.Scope.LegalEntityId, req.Scope.ProjectId, req.Scope.PropertyTypeId,
                req.Scope.TransactionKind, req.ValueJson, req.LegalReference, VersionNo = nextNo, req.EffectiveFrom, req.EffectiveTo,
                req.ChangeNote, UserId = userId,
            });
            await audit.WriteAsync("CREATE", "core.BusinessRuleVersion", id, null, req, req.Scope.LegalEntityId, ct);
            return id;
        }, IsolationLevel.ReadCommitted, ct);
    }

    /// <summary>
    /// DRAFT → PENDING_APPROVAL and starts workflow BUSINESS_RULE (variant = the rule's category, so each category has its own chain of
    /// approvers, 03 §4). The creator and the submitter are excluded from approving (SoD #3). No workflow configured ⇒ WF_NOT_CONFIGURED.
    /// </summary>
    public async Task SubmitAsync(long versionId, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.RuleManage);
        var (_, userId) = Actor();
        await Db.InTransactionAsync(async () =>
        {
            var v = await LoadAsync(versionId);
            if (v.Status != RuleStatus.Draft) throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ gửi duyệt được phiên bản ở trạng thái Nháp.");
            await EnsureSimulatedAsync(Db, v.RuleCode, v.Id);
            await ExecAsync("""
                UPDATE core.BusinessRuleVersion SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = SYSUTCDATETIME(),
                       UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME()
                WHERE Id = @Id AND Status = 'DRAFT';
                """, new { v.Id, UserId = userId });
            await workflow.SubmitAsync(new WorkflowSubmission(BusinessRuleWorkflow.DocumentType, v.Id, $"Quy tắc {v.RuleCode} – phiên bản {v.VersionNo}",
                DocumentNo: $"{v.RuleCode}#{v.VersionNo}", LegalEntityId: v.ScopeLegalEntityId, Variant: v.Category,
                ExcludedApproverIds: v.CreatedBy is { } c ? [c] : []), ct);
            await audit.WriteAsync("SUBMIT", "core.BusinessRuleVersion", v.Id, new { v.Status }, new { Status = RuleStatus.PendingApproval },
                v.ScopeLegalEntityId, ct);
        }, IsolationLevel.ReadCommitted, ct);
    }

    /// <summary>Shortcut for the caller's pending workflow task on this version (06 §1.8). Returns the version's status afterwards
    /// (still PENDING_APPROVAL when further approval levels remain).</summary>
    public Task<string> ApproveAsync(long versionId, string? comment = null, CancellationToken ct = default) =>
        ActAsync(versionId, WorkflowActions.Approve, comment, ct);

    public Task<string> RejectAsync(long versionId, string reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw ValidationException.For("reason", "Phải nêu lý do từ chối.");
        return ActAsync(versionId, WorkflowActions.Reject, reason, ct);
    }

    private async Task<string> ActAsync(long versionId, string action, string? comment, CancellationToken ct)
    {
        permissions.Ensure(PlatformPermissions.RuleApprove);
        var (_, userId) = Actor();
        var v = await LoadAsync(versionId);
        if (v.Status != RuleStatus.PendingApproval) throw new BusinessRuleException("INVALID_TRANSITION", "Phiên bản không ở trạng thái chờ duyệt.");
        var task = await workflow.FindMyPendingTaskAsync(BusinessRuleWorkflow.DocumentType, versionId, ct);
        if (task is null)
        {
            if (v.CreatedBy == userId || v.SubmittedBy == userId)
                throw new BusinessRuleException("SELF_APPROVAL_FORBIDDEN", "Người duyệt phải khác người lập / người trình quy tắc (tách biệt nhiệm vụ, SoD #3).");
            throw new BusinessRuleException("WF_NO_PENDING_TASK", "Bạn không có nhiệm vụ duyệt đang chờ cho phiên bản này.");
        }
        await workflow.ActAsync(task.Value, new WorkflowActRequest(action, comment), ct);
        return await ScalarAsync<string>("SELECT Status FROM core.BusinessRuleVersion WHERE Id = @versionId", new { versionId });
    }

    /// <summary>Retires an approved version (it stops applying). Retiring is a decision of an approver, not of the maker.</summary>
    public async Task RetireAsync(long versionId, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.RuleApprove);
        var (_, userId) = Actor();
        await TransitionAsync(versionId, "RETIRE", """
            UPDATE core.BusinessRuleVersion SET Status = 'RETIRED', UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME()
            WHERE Id = @Id AND Status = 'APPROVED' AND IsDeleted = 0;
            """, new { Id = versionId, UserId = userId }, "Chỉ ngưng được phiên bản đã duyệt.", ct);
    }

    /// <summary>LD-060: a rule set of an extension point is submitted / approved only after at least one recorded simulation.</summary>
    internal static async Task EnsureSimulatedAsync(IDbSession db, string ruleCode, long versionId)
    {
        if (!ruleCode.StartsWith(ExtensionPoints.RuleCodePrefix, StringComparison.Ordinal)) return;
        if (await db.Connection.ExecuteScalarAsync<int>(Engine.RuleEngineAdministration.SimulatedSql, new { Id = versionId }, db.Transaction) == 0)
            throw new BusinessRuleException("RULE_NOT_SIMULATED",
                "Bộ quy tắc của điểm mở rộng phải được mô phỏng ít nhất một lần trước khi gửi duyệt / kích hoạt (LD-060).");
    }

    internal static void EnsureScopeAllowed(string allowedScopes, RuleScope scope)
    {
        var allowed = allowedScopes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        void Check(bool used, string name)
        {
            if (used && !allowed.Contains(name))
                throw new BusinessRuleException("RULE_SCOPE_NOT_ALLOWED", $"Quy tắc này không cho phép cấu hình theo phạm vi {name}.");
        }
        Check(scope.LegalEntityId.HasValue, "LEGAL_ENTITY");
        Check(scope.ProjectId.HasValue, "PROJECT");
        Check(scope.PropertyTypeId.HasValue, "PROPERTY_TYPE");
        Check(scope.TransactionKind is not null, "TRANSACTION_KIND");
    }

    private Task TransitionAsync(long id, string action, string sql, object args, string invalidMessage, CancellationToken ct) =>
        Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM core.BusinessRuleVersion WHERE Id = @id AND IsDeleted = 0", new { id }) == 0)
                throw new NotFoundException("Phiên bản quy tắc", id);
            if (await ExecAsync(sql, args) == 0) throw new BusinessRuleException("INVALID_TRANSITION", invalidMessage);
            await audit.WriteAsync(action, "core.BusinessRuleVersion", id, null, args, null, ct);
        }, IsolationLevel.ReadCommitted, ct);

    private async Task<VersionRow> LoadAsync(long id) =>
        await FirstAsync<VersionRow>("""
            SELECT v.Id, v.DefinitionId, d.RuleCode, v.ScopeLegalEntityId, v.ScopeProjectId, v.ScopePropertyTypeId, v.ScopeTransactionKind,
                   v.ValueJson, v.LegalReference, v.VersionNo, v.EffectiveFrom, v.EffectiveTo, v.Status, v.CreatedBy, v.SubmittedBy, d.AllowedScopes,
                   d.Category
            FROM core.BusinessRuleVersion v WITH (UPDLOCK)
            JOIN core.BusinessRuleDefinition d ON d.Id = v.DefinitionId
            WHERE v.Id = @Id AND v.IsDeleted = 0;
            """, new { Id = id }) ?? throw new NotFoundException("Phiên bản quy tắc", id);

    private Task AppLockAsync(long definitionId, RuleScope s) => RuleLocks.AcquireAsync(Db, ctx.Current.TenantId, definitionId, s);

    private (long TenantId, long UserId) Actor()
    {
        var c = ctx.Current;
        if (c.TenantId is null || c.UserId is null) throw new UnauthorizedException();
        return (c.TenantId.Value, c.UserId.Value);
    }

    private static void ValidateJson(string json)
    {
        try { using var _ = JsonDocument.Parse(json); }
        catch (JsonException) { throw new BusinessRuleException("RULE_SCHEMA_INVALID", "Giá trị quy tắc không phải JSON hợp lệ."); }
    }
}
