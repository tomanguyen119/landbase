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
/// Maker-checker workflow for rule values (ADR-005, 05 SoD #1): DRAFT → PENDING_APPROVAL → APPROVED | REJECTED; APPROVED → RETIRED.
/// The approver must differ from the creator (also a CHECK constraint); an approved version is immutable (trigger V101):
/// a change of value is a new version. Approval is serialised per rule + scope (sp_getapplock) so two concurrent approvals cannot
/// create overlapping effective ranges.
/// </summary>
public sealed class RuleAdministration(IDbSession db, IDataContextAccessor ctx, IPermissionChecker permissions, IAuditLog audit) : RepositoryBase(db)
{
    private sealed record VersionRow(long Id, long DefinitionId, string RuleCode, long? ScopeLegalEntityId, long? ScopeProjectId,
        long? ScopePropertyTypeId, string? ScopeTransactionKind, string ValueJson, string? LegalReference, int VersionNo, DateOnly EffectiveFrom,
        DateOnly? EffectiveTo, string Status, long? CreatedBy, string AllowedScopes);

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

    public async Task SubmitAsync(long versionId, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.RuleManage);
        var (_, userId) = Actor();
        await TransitionAsync(versionId, "SUBMIT", """
            UPDATE core.BusinessRuleVersion SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = SYSUTCDATETIME(),
                   UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME()
            WHERE Id = @Id AND Status = 'DRAFT' AND IsDeleted = 0;
            """, new { Id = versionId, UserId = userId }, "Chỉ gửi duyệt được phiên bản ở trạng thái Nháp.", ct);
    }

    public async Task RejectAsync(long versionId, string reason, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.RuleApprove);
        if (string.IsNullOrWhiteSpace(reason)) throw ValidationException.For("reason", "Phải nêu lý do từ chối.");
        var (_, userId) = Actor();
        await TransitionAsync(versionId, "REJECT", """
            UPDATE core.BusinessRuleVersion SET Status = 'REJECTED', ChangeNote = LEFT(CONCAT(ChangeNote, N' | Từ chối: ', @Reason), 1000),
                   UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME()
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL' AND IsDeleted = 0;
            """, new { Id = versionId, UserId = userId, Reason = reason }, "Chỉ từ chối được phiên bản đang chờ duyệt.", ct);
    }

    /// <summary>
    /// Approves a pending version. An older approved open-ended version of the same scope starting earlier is closed the day before;
    /// any other overlap is refused (RULE_VERSION_OVERLAP) – the person must retire or close the older version explicitly.
    /// </summary>
    public async Task ApproveAsync(long versionId, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.RuleApprove);
        var (_, userId) = Actor();
        await Db.InTransactionAsync(async () =>
        {
            var v = await LoadAsync(versionId);
            if (v.Status != RuleStatus.PendingApproval) throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ duyệt được phiên bản đang chờ duyệt.");
            if (v.CreatedBy is null || v.CreatedBy == userId)
                throw new BusinessRuleException("SELF_APPROVAL_FORBIDDEN", "Người duyệt phải khác người lập quy tắc (tách biệt nhiệm vụ, SoD #3).");

            await AppLockAsync(v.DefinitionId, new RuleScope(v.ScopeLegalEntityId, v.ScopeProjectId, v.ScopePropertyTypeId, v.ScopeTransactionKind));
            var approved = (await QueryAsync<RuleVersionRow>("""
                SELECT v.Id, v.DefinitionId, d.RuleCode, v.ScopeLegalEntityId, v.ScopeProjectId, v.ScopePropertyTypeId, v.ScopeTransactionKind,
                       v.ValueJson, v.LegalReference, v.VersionNo, v.EffectiveFrom, v.EffectiveTo, v.Status
                FROM core.BusinessRuleVersion v WITH (UPDLOCK, HOLDLOCK)
                JOIN core.BusinessRuleDefinition d ON d.Id = v.DefinitionId
                WHERE v.DefinitionId = @DefinitionId AND v.Status = 'APPROVED' AND v.IsDeleted = 0 AND v.Id <> @Id;
                """, new { v.DefinitionId, v.Id })).ToList();

            var me = ToRow(v);
            foreach (var other in approved.Where(o => RuleResolver.SameScope(o, me)))
            {
                if (!RuleResolver.Overlaps(other.EffectiveFrom, other.EffectiveTo, me.EffectiveFrom, me.EffectiveTo)) continue;
                if (other.EffectiveTo is null && other.EffectiveFrom < me.EffectiveFrom)
                {
                    // Close the previous open-ended version: the immutability trigger allows exactly this change (V101).
                    await ExecAsync("""
                        UPDATE core.BusinessRuleVersion SET EffectiveTo = @To, UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME() WHERE Id = @Id;
                        """, new { other.Id, To = me.EffectiveFrom.AddDays(-1), UserId = userId });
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
                """, new { v.Id, UserId = userId });
            await audit.WriteAsync("APPROVE", "core.BusinessRuleVersion", v.Id, new { v.Status }, new { Status = RuleStatus.Approved }, v.ScopeLegalEntityId, ct);
        }, IsolationLevel.ReadCommitted, ct);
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
                   v.ValueJson, v.LegalReference, v.VersionNo, v.EffectiveFrom, v.EffectiveTo, v.Status, v.CreatedBy, d.AllowedScopes
            FROM core.BusinessRuleVersion v WITH (UPDLOCK)
            JOIN core.BusinessRuleDefinition d ON d.Id = v.DefinitionId
            WHERE v.Id = @Id AND v.IsDeleted = 0;
            """, new { Id = id }) ?? throw new NotFoundException("Phiên bản quy tắc", id);

    private static RuleVersionRow ToRow(VersionRow v) => new(v.Id, v.DefinitionId, v.RuleCode, v.ScopeLegalEntityId, v.ScopeProjectId,
        v.ScopePropertyTypeId, v.ScopeTransactionKind, v.ValueJson, v.LegalReference, v.VersionNo, v.EffectiveFrom, v.EffectiveTo, v.Status);

    private Task AppLockAsync(long definitionId, RuleScope s) =>
        Db.Connection.ExecuteAsync("""
            DECLARE @r int;
            EXEC @r = sys.sp_getapplock @Resource = @Res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
            IF @r < 0 THROW 51002, 'RULE_LOCK_TIMEOUT', 1;
            """, new { Res = $"rule:{ctx.Current.TenantId}:{definitionId}:{s.LegalEntityId}:{s.ProjectId}:{s.PropertyTypeId}:{s.TransactionKind}" },
            Db.Transaction);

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
