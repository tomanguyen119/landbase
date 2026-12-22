using System.Text.RegularExpressions;
using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Workflow;

public sealed record StepInput(int StepNo, string StepName, string ApprovalMode, string ApproverType, long? ApproverRoleId, long? ApproverUserId,
    decimal? MinAmount, int? SlaHours, bool AllowDelegate = true);
/// <param name="AllowSelfApproval">ADR-129: the maker (and the other people the module excludes) may approve their own document. Optional, default
/// false; refused for a document type whose <see cref="WorkflowDocumentType.SelfApprovalPossible"/> is false.</param>
public sealed record DefinitionInput(string WorkflowCode, string WorkflowName, string DocumentType, string? Variant, long? LegalEntityId,
    decimal? MinAmount, decimal? MaxAmount, int Priority, IReadOnlyList<StepInput> Steps, bool AllowSelfApproval = false);
public sealed record StepDto(long Id, int StepNo, string StepName, string ApprovalMode, string ApproverType, long? ApproverRoleId,
    long? ApproverUserId, decimal? MinAmount, int? SlaHours, bool AllowDelegate);
public sealed record DefinitionDto(long Id, string WorkflowCode, string WorkflowName, string DocumentType, string? Variant, long? LegalEntityId,
    decimal? MinAmount, decimal? MaxAmount, int Priority, int VersionNo, bool IsActive, DateTime CreatedAt, long? CreatedBy, bool AllowSelfApproval)
{
    public IReadOnlyList<StepDto> Steps { get; init; } = [];
}
public sealed record DocumentTypeDto(string Code, string Name, string ModuleCode, string ApprovePermission, IReadOnlyList<string> Variants,
    bool SupportsReturn, bool SelfApprovalPossible);
public sealed record DelegationInput(long? FromUserId, long ToUserId, string? DocumentType, DateOnly StartDate, DateOnly EndDate, string? Reason);
public sealed record DelegationDto(long Id, long FromUserId, long ToUserId, string? DocumentType, DateOnly StartDate, DateOnly EndDate, string Status,
    string? Reason, DateTime CreatedAt, string? FromName = null, string? ToName = null);

/// <summary>
/// Workflow definitions (versioned: saving creates a new version and retires the previous active one; running requests keep the version
/// they started with) and approval delegations (06 §3.4). Every change is audited.
/// A definition cannot widen who may approve: each ROLE step's role must contain the document type's approve permission, a USER step's user
/// must hold it, TENANT_ADMIN is accepted only where administrators hold the permission implicitly, DEPARTMENT_HEAD / DIRECT_MANAGER are
/// resolved from the submitter's org chart (ADR-074) – and the engine checks the permission at run time.
/// AllowSelfApproval (ADR-129) is the one separation-of-duties rule a definition may relax, never for rights / administration / security types;
/// it is part of the audited definition (CREATE wf.WorkflowDefinition, after.AllowSelfApproval).
/// </summary>
public sealed partial class WorkflowAdministration(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IPermissionDirectory directory,
    IUserDirectory users, IModuleRegistry registry, INotificationSink notifications, IAuditLog audit, IClock clock) : RepositoryBase(db)
{
    private static readonly string[] Modes = ["ANY", "ALL"];
    private static readonly string[] ApproverTypes = ["ROLE", "USER", "TENANT_ADMIN", "DEPARTMENT_HEAD", "DIRECT_MANAGER"];

    [GeneratedRegex("^[A-Z][A-Z0-9_]{1,49}$")]
    private static partial Regex CodePattern();

    public IReadOnlyList<DocumentTypeDto> DocumentTypes() =>
        registry.WorkflowDocumentTypes.OrderBy(t => t.Code, StringComparer.Ordinal)
            .Select(t => new DocumentTypeDto(t.Code, t.Name, t.ModuleCode, t.ApprovePermission, t.Variants, t.SupportsReturn, t.SelfApprovalPossible))
            .ToList();

    public async Task<IReadOnlyList<DefinitionDto>> ListDefinitionsAsync(string? documentType, bool includeInactive)
    {
        permissions.Ensure(PlatformPermissions.WorkflowDefinitionView);
        var defs = (await QueryAsync<DefinitionDto>("""
            SELECT Id, WorkflowCode, WorkflowName, DocumentType, Variant, LegalEntityId, MinAmount, MaxAmount, Priority, VersionNo, IsActive,
                   CreatedAt, CreatedBy, AllowSelfApproval
            FROM wf.WorkflowDefinition
            WHERE IsDeleted = 0 AND (@documentType IS NULL OR DocumentType = @documentType) AND (@includeInactive = 1 OR IsActive = 1)
            ORDER BY DocumentType, WorkflowCode, VersionNo DESC;
            """, new { documentType, includeInactive })).ToList();
        if (defs.Count == 0) return defs;
        var steps = (await QueryAsync<(long DefinitionId, long Id, int StepNo, string StepName, string ApprovalMode, string ApproverType,
            long? ApproverRoleId, long? ApproverUserId, decimal? MinAmount, int? SlaHours, bool AllowDelegate)>("""
            SELECT DefinitionId, Id, StepNo, StepName, ApprovalMode, ApproverType, ApproverRoleId, ApproverUserId, MinAmount, SlaHours, AllowDelegate
            FROM wf.WorkflowStep WHERE DefinitionId IN @Ids ORDER BY StepNo;
            """, new { Ids = defs.Select(d => d.Id).ToArray() })).ToLookup(x => x.DefinitionId);
        return defs.Select(d => d with
        {
            Steps = steps[d.Id].Select(x => new StepDto(x.Id, x.StepNo, x.StepName, x.ApprovalMode, x.ApproverType, x.ApproverRoleId,
                x.ApproverUserId, x.MinAmount, x.SlaHours, x.AllowDelegate)).ToList(),
        }).ToList();
    }

    public async Task<DefinitionDto> GetDefinitionAsync(long id) =>
        (await ListDefinitionsAsync(null, includeInactive: true)).FirstOrDefault(d => d.Id == id) ?? throw new NotFoundException("Định nghĩa workflow", id);

    public async Task<long> SaveDefinitionAsync(DefinitionInput input, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.WorkflowDefinitionManage);
        var code = (input.WorkflowCode ?? "").Trim().ToUpperInvariant();
        if (!CodePattern().IsMatch(code)) throw ValidationException.For("workflowCode", "Mã gồm chữ in hoa, số, gạch dưới; 2–50 ký tự.");
        var name = Required(input.WorkflowName, "workflowName", 200);
        var type = registry.WorkflowDocumentTypes.FirstOrDefault(t => t.Code == input.DocumentType)
                   ?? throw ValidationException.For("documentType", "Loại chứng từ chưa được đăng ký.");
        if (input.Variant is not null && !type.Variants.Contains(input.Variant))
            throw ValidationException.For("variant", type.Variants.Count == 0
                ? "Loại chứng từ này không có biến thể."
                : $"Biến thể hợp lệ: {string.Join(", ", type.Variants)}.");
        if (input.AllowSelfApproval && !type.SelfApprovalPossible)
            throw new BusinessRuleException("WF_SELF_APPROVAL_NOT_ALLOWED_FOR_TYPE",
                $"Loại chứng từ '{type.Name}' cấp quyền hoặc thay đổi quản trị / bảo mật nên luôn cần người thứ hai duyệt; không thể cho phép người lập tự duyệt.");
        if (input.MinAmount is < 0) throw ValidationException.For("minAmount", "Không được âm.");
        if (input.MinAmount is { } mi && input.MaxAmount is { } ma && ma < mi) throw ValidationException.For("maxAmount", "Phải ≥ giá trị tối thiểu.");
        if (input.Priority is < 0 or > 1000) throw ValidationException.For("priority", "Từ 0 đến 1000.");
        var steps = input.Steps ?? [];
        if (steps.Count is < 1 or > 20) throw ValidationException.For("steps", "Từ 1 đến 20 bước.");
        if (steps.Any(s => s.StepNo < 1) || steps.Select(s => s.StepNo).Distinct().Count() != steps.Count)
            throw ValidationException.For("steps", "Số thứ tự bước phải duy nhất và ≥ 1.");

        return await Db.InTransactionAsync(async () =>
        {
            if (input.LegalEntityId is { } le
                && await ScalarAsync<int>("SELECT COUNT(*) FROM core.LegalEntity WHERE Id = @le AND IsDeleted = 0", new { le }) == 0)
                throw ValidationException.For("legalEntityId", "Pháp nhân không tồn tại.");
            foreach (var s in steps) await ValidateStepAsync(s, type, input.LegalEntityId, ct);

            await Db.Connection.ExecuteAsync("""
                DECLARE @r int;
                EXEC @r = sys.sp_getapplock @Resource = @Res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
                IF @r < 0 THROW 51011, 'WF_DEFINITION_LOCK_TIMEOUT', 1;
                """, new { Res = $"wfdef:{me.TenantId}:{code}" }, Db.Transaction);
            var previous = (await QueryAsync<(long Id, string DocumentType)>(
                "SELECT Id, DocumentType FROM wf.WorkflowDefinition WHERE WorkflowCode = @code AND IsDeleted = 0", new { code })).ToList();
            if (previous.Count > 0 && previous.Any(p => p.DocumentType != type.Code))
                throw ValidationException.For("workflowCode", "Mã này đang dùng cho loại chứng từ khác.");
            var version = await ScalarAsync<int>("SELECT ISNULL(MAX(VersionNo), 0) + 1 FROM wf.WorkflowDefinition WHERE WorkflowCode = @code", new { code });
            await ExecAsync("""
                UPDATE wf.WorkflowDefinition SET IsActive = 0, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE WorkflowCode = @code AND IsActive = 1 AND IsDeleted = 0;
                """, new { code, me.UserId });
            var id = await ScalarAsync<long>("""
                INSERT wf.WorkflowDefinition (TenantId, WorkflowCode, WorkflowName, DocumentType, Variant, LegalEntityId, MinAmount, MaxAmount,
                    Priority, VersionNo, IsActive, AllowSelfApproval, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@TenantId, @code, @name, @DocumentType, @Variant, @LegalEntityId, @MinAmount, @MaxAmount, @Priority, @version, 1,
                    @AllowSelfApproval, @UserId);
                """, new { me.TenantId, code, name, input.DocumentType, input.Variant, input.LegalEntityId, input.MinAmount, input.MaxAmount,
                           input.Priority, version, input.AllowSelfApproval, me.UserId });
            foreach (var s in steps.OrderBy(s => s.StepNo))
                await ExecAsync("""
                    INSERT wf.WorkflowStep (TenantId, DefinitionId, StepNo, StepName, ApprovalMode, ApproverType, ApproverRoleId, ApproverUserId,
                        MinAmount, SlaHours, AllowDelegate, CreatedBy)
                    VALUES (@TenantId, @id, @StepNo, @StepName, @ApprovalMode, @ApproverType, @ApproverRoleId, @ApproverUserId, @MinAmount, @SlaHours,
                        @AllowDelegate, @UserId);
                    """, new { me.TenantId, id, s.StepNo, StepName = s.StepName.Trim(), s.ApprovalMode, s.ApproverType,
                               ApproverRoleId = s.ApproverType == "ROLE" ? s.ApproverRoleId : null,
                               ApproverUserId = s.ApproverType == "USER" ? s.ApproverUserId : null, s.MinAmount, s.SlaHours, s.AllowDelegate,
                               me.UserId });
            await audit.WriteAsync("CREATE", "wf.WorkflowDefinition", id, previous.Count == 0 ? null : new { PreviousIds = previous.Select(p => p.Id) },
                input with { WorkflowCode = code }, input.LegalEntityId, ct);
            return id;
        }, ct: ct);
    }

    public async Task DeactivateDefinitionAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.WorkflowDefinitionManage);
        await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM wf.WorkflowDefinition WHERE Id = @id AND IsDeleted = 0", new { id }) == 0)
                throw new NotFoundException("Định nghĩa workflow", id);
            if (await ExecAsync("""
                    UPDATE wf.WorkflowDefinition SET IsActive = 0, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND IsActive = 1;
                    """, new { id, me.UserId }) == 0)
                throw new BusinessRuleException("INVALID_TRANSITION", "Định nghĩa đã ngừng áp dụng.");
            await audit.WriteAsync("DEACTIVATE", "wf.WorkflowDefinition", id, new { IsActive = true }, new { IsActive = false }, null, ct);
        }, ct: ct);
    }

    private async Task ValidateStepAsync(StepInput s, WorkflowDocumentType type, long? legalEntityId, CancellationToken ct)
    {
        Required(s.StepName, "steps.stepName", 200);
        if (!Modes.Contains(s.ApprovalMode)) throw ValidationException.For("steps.approvalMode", "ANY hoặc ALL.");
        if (!ApproverTypes.Contains(s.ApproverType)) throw ValidationException.For("steps.approverType", "ROLE, USER, TENANT_ADMIN, DEPARTMENT_HEAD hoặc DIRECT_MANAGER.");
        if (s.SlaHours is < 1 or > 8760) throw ValidationException.For("steps.slaHours", "Từ 1 đến 8760 giờ.");
        if (s.MinAmount is < 0) throw ValidationException.For("steps.minAmount", "Không được âm.");
        switch (s.ApproverType)
        {
            case "ROLE":
                if (s.ApproverRoleId is not { } roleId) throw ValidationException.For("steps.approverRoleId", "Chọn vai trò duyệt.");
                if (await ScalarAsync<int>("SELECT COUNT(*) FROM core.Role WHERE Id = @roleId AND IsDeleted = 0", new { roleId }) == 0)
                    throw ValidationException.For("steps.approverRoleId", "Vai trò không tồn tại.");
                if (await ScalarAsync<int>("""
                        SELECT COUNT(*) FROM core.RolePermission rp JOIN core.Permission p ON p.Id = rp.PermissionId
                        WHERE rp.RoleId = @roleId AND p.PermissionCode = @Code;
                        """, new { roleId, Code = type.ApprovePermission }) == 0)
                    throw ValidationException.For("steps.approverRoleId", $"Vai trò này không có quyền {type.ApprovePermission} nên không thể duyệt '{type.Name}'.");
                break;
            case "USER":
                if (s.ApproverUserId is not { } userId) throw ValidationException.For("steps.approverUserId", "Chọn người duyệt.");
                if (!(await directory.UsersHoldingAsync(type.ApprovePermission, legalEntityId, [userId], ct)).Contains(userId))
                    throw ValidationException.For("steps.approverUserId",
                        $"Người này không phải người dùng nội bộ đang hoạt động có quyền {type.ApprovePermission} trên phạm vi của định nghĩa.");
                break;
            case "DEPARTMENT_HEAD" or "DIRECT_MANAGER":
                // Resolved from the submitter's employee profile when the step starts (ADR-074); the engine then requires the approve
                // permission on the document's legal entity, so the definition does not widen who may approve.
                break;
            default: // TENANT_ADMIN
                if (!PlatformPermissions.TenantAdminImplicit.Contains(type.ApprovePermission))
                    throw ValidationException.For("steps.approverType", $"Quản trị tenant không có quyền {type.ApprovePermission}; hãy chọn vai trò.");
                break;
        }
    }

    // ------------------------------------------------------------------------------------------------------------ delegations

    public async Task<IReadOnlyList<DelegationDto>> ListDelegationsAsync(bool all)
    {
        if (all) permissions.Ensure(PlatformPermissions.WorkflowDelegationManage);
        var list = (await QueryAsync<DelegationRow>("""
            SELECT Id, FromUserId, ToUserId, DocumentType, StartDate, EndDate, Status, Reason, CreatedAt FROM wf.ApprovalDelegation
            WHERE IsDeleted = 0 AND (@all = 1 OR FromUserId = @UserId OR ToUserId = @UserId)
            ORDER BY StartDate DESC, Id DESC;
            """, new { all, me.UserId })).ToList();
        // Names through the identity directory (core.AppUser is read only by Platform.Identity).
        var names = (await users.GetUsersAsync(list.SelectMany(d => new[] { d.FromUserId, d.ToUserId }).Distinct().ToList())).ToDictionary(u => u.Id, u => u.FullName);
        return list.Select(d => new DelegationDto(d.Id, d.FromUserId, d.ToUserId, d.DocumentType, d.StartDate, d.EndDate, d.Status, d.Reason, d.CreatedAt,
            names.GetValueOrDefault(d.FromUserId), names.GetValueOrDefault(d.ToUserId))).ToList();
    }

    private sealed record DelegationRow(long Id, long FromUserId, long ToUserId, string? DocumentType, DateOnly StartDate, DateOnly EndDate, string Status,
        string? Reason, DateTime CreatedAt);

    /// <summary>
    /// From its start date, new approval tasks of the delegator go to the delegate – provided the delegate holds the approve permission
    /// themselves (checked when each task is created). Tasks already assigned stay; they can be handed over with the task's DELEGATE action.
    /// </summary>
    public async Task<long> CreateDelegationAsync(DelegationInput input, CancellationToken ct = default)
    {
        var from = input.FromUserId ?? me.UserId;
        if (from != me.UserId) permissions.Ensure(PlatformPermissions.WorkflowDelegationManage);
        if (me.UserType != "INTERNAL") throw new ForbiddenException();
        if (input.ToUserId == from) throw ValidationException.For("toUserId", "Không thể ủy quyền cho chính mình.");
        if (input.DocumentType is { } dt && registry.WorkflowDocumentTypes.All(t => t.Code != dt))
            throw ValidationException.For("documentType", "Loại chứng từ chưa được đăng ký.");
        if (input.EndDate < input.StartDate) throw ValidationException.For("endDate", "Ngày kết thúc phải ≥ ngày bắt đầu.");
        if (input.EndDate < clock.BusinessToday) throw ValidationException.For("endDate", "Thời gian ủy quyền đã qua.");
        if (input.EndDate.DayNumber - input.StartDate.DayNumber > 366) throw ValidationException.For("endDate", "Mỗi lần ủy quyền tối đa 1 năm.");
        if (input.Reason is { Length: > 500 }) throw ValidationException.For("reason", "Tối đa 500 ký tự.");
        var people = (await users.GetUsersAsync([from, input.ToUserId], ct)).ToDictionary(u => u.Id);
        if (!people.TryGetValue(from, out var f) || !f.IsActive || f.UserType != "INTERNAL")
            throw ValidationException.For("fromUserId", "Người ủy quyền phải là người dùng nội bộ đang hoạt động.");
        if (!people.TryGetValue(input.ToUserId, out var t) || !t.IsActive || t.UserType != "INTERNAL")
            throw ValidationException.For("toUserId", "Người nhận phải là người dùng nội bộ đang hoạt động.");

        return await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("""
                    SELECT COUNT(*) FROM wf.ApprovalDelegation WITH (UPDLOCK, HOLDLOCK)
                    WHERE FromUserId = @from AND Status = 'ACTIVE' AND IsDeleted = 0 AND StartDate <= @EndDate AND EndDate >= @StartDate
                      AND (DocumentType IS NULL OR @DocumentType IS NULL OR DocumentType = @DocumentType);
                    """, new { from, input.StartDate, input.EndDate, input.DocumentType }) > 0)
                throw new ConflictException("Đã có ủy quyền trùng thời gian cho loại chứng từ này.", "WF_DELEGATION_OVERLAP");
            var id = await ScalarAsync<long>("""
                INSERT wf.ApprovalDelegation (TenantId, FromUserId, ToUserId, DocumentType, StartDate, EndDate, Status, Reason, CreatedBy)
                OUTPUT inserted.Id VALUES (@TenantId, @from, @ToUserId, @DocumentType, @StartDate, @EndDate, 'ACTIVE', @Reason, @UserId);
                """, new { me.TenantId, from, input.ToUserId, input.DocumentType, input.StartDate, input.EndDate, input.Reason, me.UserId });
            await audit.WriteAsync("CREATE", "wf.ApprovalDelegation", id, null, input with { FromUserId = from }, null, ct);
            await notifications.NotifyAsync([input.ToUserId], "APPROVAL", $"Bạn được ủy quyền phê duyệt thay {f.FullName}",
                $"Từ {input.StartDate:dd/MM/yyyy} đến {input.EndDate:dd/MM/yyyy}", "wf.ApprovalDelegation", id, ct);
            return id;
        }, ct: ct);
    }

    public async Task CancelDelegationAsync(long id, CancellationToken ct = default)
    {
        await Db.InTransactionAsync(async () =>
        {
            var from = await FirstAsync<long?>("SELECT FromUserId FROM wf.ApprovalDelegation WHERE Id = @id AND IsDeleted = 0", new { id });
            if (from is null || (from != me.UserId && !permissions.Has(PlatformPermissions.WorkflowDelegationManage)))
                throw new NotFoundException("Ủy quyền", id);
            if (await ExecAsync("""
                    UPDATE wf.ApprovalDelegation SET Status = 'CANCELLED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'ACTIVE';
                    """, new { id, me.UserId }) == 0)
                throw new BusinessRuleException("INVALID_TRANSITION", "Ủy quyền đã hủy.");
            await audit.WriteAsync("CANCEL", "wf.ApprovalDelegation", id, new { Status = "ACTIVE" }, new { Status = "CANCELLED" }, null, ct);
        }, ct: ct);
    }

    private static string Required(string? value, string field, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) throw ValidationException.For(field, "Bắt buộc nhập.");
        if (value.Trim().Length > max) throw ValidationException.For(field, $"Tối đa {max} ký tự.");
        return value.Trim();
    }
}
