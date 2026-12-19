using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Authorization;

public sealed record CreateLegalEntityRequest(string Code, string LegalName, string EntityType, string? ShortName, string? TaxCode, bool IsDeveloper);
public sealed record LegalEntityDto(long Id, string LegalEntityCode, string LegalName, string? ShortName, string? TaxCode, string EntityType,
    bool IsDeveloper, string Status);
/// <summary>ADR-103: every editable field of a legal entity, with the RowVersion the edit must send back.</summary>
public sealed record LegalEntityDetailDto(long Id, string LegalEntityCode, string LegalName, string? ShortName, string? TaxCode, string? EnterpriseRegNo,
    string? RegisteredAddress, string? LegalRepName, string? LegalRepTitle, string EntityType, bool IsDeveloper, bool HasForeignInvestment,
    string BaseCurrencyCode, string AccountingRegime, string Status, string RowVersion);
/// <summary>ADR-103: edit of a legal entity. The code, base currency, accounting regime and status are not edited here.</summary>
public sealed record UpdateLegalEntityRequest(string? LegalName, string? ShortName, string? TaxCode, string? EnterpriseRegNo, string? RegisteredAddress,
    string? LegalRepName, string? LegalRepTitle, string? EntityType, bool? IsDeveloper, bool? HasForeignInvestment, string? RowVersion);
/// <summary>A legal entity the signed-in user belongs to (06 §3.2 GET /core/me/legal-entities – the context switcher).</summary>
public sealed record MyLegalEntityDto(long Id, string LegalEntityCode, string LegalName, string? ShortName, bool IsDefault);
public sealed record UpdateRoleRequest(string Name, string? Description, IReadOnlyList<string> Permissions);
public sealed record CreateRoleRequest(string Code, string Name, string? Description, IReadOnlyList<string> Permissions);
public sealed record RoleDto(long Id, string RoleCode, string RoleName, string? Description, IReadOnlyList<string> Permissions, bool RequiresMfa = false);
public sealed record PermissionDto(string PermissionCode, string ModuleCode, string Risk, bool RequiresStepUp, string AllowedUserTypes, bool HumanOnly,
    string? Description);
public sealed record AssignRoleRequest(long RoleId, string ScopeJson, DateOnly? ValidFrom, DateOnly? ValidTo);
public sealed record RoleAssignmentDto(long Id, long UserId, long RoleId, string RoleCode, string ScopeJson, DateOnly? ValidFrom, DateOnly? ValidTo,
    string Status, long? ApprovedBy, DateTime? ApprovedAt);
public sealed record AssignRoleResult(long Id, string Status, long? WorkflowInstanceId);

/// <summary>
/// Legal entities, roles and role assignments (06 §3.2). Every change is audited. Rules enforced here:
/// a role contains only catalogued permissions meant for internal users; nobody changes their own role assignments (SoD #15);
/// a scope is validated (05 §3.1) and its legal entities must exist in the tenant.
/// a role holding a critical permission is granted only after a second person approves (workflow ROLE_ASSIGNMENT, 05 §8, §9 #15):
/// until then the assignment is PENDING_APPROVAL and grants nothing.
/// Not yet: the "assigner's scope must cover the assigned scope" check (comes with the Scope Resolver).
/// </summary>
public sealed class AccessAdministration(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IAuditLog audit, IModuleRegistry registry,
    IUserDirectory users, IWorkflowEngine workflow)
    : RepositoryBase(db)
{
    public async Task<IReadOnlyList<LegalEntityDto>> ListLegalEntitiesAsync()
    {
        permissions.Ensure(PlatformPermissions.LegalEntityView);
        return (await QueryAsync<LegalEntityDto>("""
            SELECT Id, LegalEntityCode, LegalName, ShortName, TaxCode, EntityType, IsDeveloper, Status
            FROM core.LegalEntity WHERE IsDeleted = 0 ORDER BY LegalEntityCode;
            """)).ToList();
    }

    /// <summary>The caller's own active memberships – any signed-in user may list them (no catalogue permission needed).</summary>
    public async Task<IReadOnlyList<MyLegalEntityDto>> MyLegalEntitiesAsync() =>
        (await QueryAsync<MyLegalEntityDto>("""
            SELECT le.Id, le.LegalEntityCode, le.LegalName, le.ShortName, ule.IsDefault
            FROM core.UserLegalEntity ule JOIN core.LegalEntity le ON le.Id = ule.LegalEntityId
            WHERE ule.UserId = @UserId AND le.IsDeleted = 0 AND le.Status = 'ACTIVE'
            ORDER BY ule.IsDefault DESC, le.LegalEntityCode;
            """, new { me.UserId })).ToList();

    public async Task<long> CreateLegalEntityAsync(CreateLegalEntityRequest req, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.LegalEntityManage);
        Require(req.Code, "code", 50);
        Require(req.LegalName, "legalName", 200);
        return await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM core.LegalEntity WHERE LegalEntityCode = @Code AND IsDeleted = 0", new { req.Code }) > 0)
                throw new ConflictException("Mã pháp nhân đã tồn tại.", "CORE_LEGAL_ENTITY_CODE_DUPLICATE");
            if (req.TaxCode is not null && await ScalarAsync<int>("SELECT COUNT(*) FROM core.LegalEntity WHERE TaxCode = @TaxCode AND IsDeleted = 0",
                    new { req.TaxCode }) > 0)
                throw new ConflictException("Mã số thuế đã tồn tại.", "CORE_TAX_CODE_DUPLICATE");
            var id = await ScalarAsync<long>("""
                INSERT core.LegalEntity (TenantId, LegalEntityCode, LegalName, ShortName, TaxCode, EntityType, IsDeveloper, CreatedBy)
                OUTPUT inserted.Id VALUES (@TenantId, @Code, @LegalName, @ShortName, @TaxCode, @EntityType, @IsDeveloper, @UserId);
                """, new { me.TenantId, req.Code, req.LegalName, req.ShortName, req.TaxCode, req.EntityType, req.IsDeveloper, me.UserId });
            await audit.WriteAsync("CREATE", "core.LegalEntity", id, null, req, id, ct);
            return id;
        }, ct: ct);
    }

    private static readonly IReadOnlySet<string> EntityTypes = new HashSet<string>(StringComparer.Ordinal)
        { "HOLDING", "PROJECT_COMPANY", "DISTRIBUTION", "OPERATIONS", "CONSTRUCTION", "OTHER" };

    private sealed record LegalEntityRow(long Id, string LegalEntityCode, string LegalName, string? ShortName, string? TaxCode, string? EnterpriseRegNo,
        string? RegisteredAddress, string? LegalRepName, string? LegalRepTitle, string EntityType, bool IsDeveloper, bool HasForeignInvestment,
        string BaseCurrencyCode, string AccountingRegime, string Status, byte[] RowVersion)
    {
        public LegalEntityDetailDto ToDto() => new(Id, LegalEntityCode, LegalName, ShortName, TaxCode, EnterpriseRegNo, RegisteredAddress, LegalRepName,
            LegalRepTitle, EntityType, IsDeveloper, HasForeignInvestment, BaseCurrencyCode, AccountingRegime, Status, Convert.ToBase64String(RowVersion));
    }

    private Task<LegalEntityRow?> LoadLegalEntityAsync(long id) => FirstAsync<LegalEntityRow>("""
        SELECT Id, LegalEntityCode, LegalName, ShortName, TaxCode, EnterpriseRegNo, RegisteredAddress, LegalRepName, LegalRepTitle, EntityType,
               IsDeveloper, HasForeignInvestment, BaseCurrencyCode, AccountingRegime, Status, RowVersion
        FROM core.LegalEntity WHERE Id = @id AND IsDeleted = 0;
        """, new { id });

    /// <summary>ADR-103: one legal entity with every editable field (RLS: another tenant's id is not found).</summary>
    public async Task<LegalEntityDetailDto> GetLegalEntityAsync(long id)
    {
        permissions.Ensure(PlatformPermissions.LegalEntityView);
        return (await LoadLegalEntityAsync(id) ?? throw new NotFoundException("Pháp nhân", id)).ToDto();
    }

    /// <summary>
    /// ADR-103: edit the information of a legal entity (name, tax code, enterprise registration, address, legal representative, type, flags).
    /// core.legalentity.manage is critical with a fresh step-up, so a tax code change is covered by the same step-up. Optimistic concurrency by
    /// RowVersion; the audit keeps only the fields that changed, before and after. Code, base currency, accounting regime and status stay as they are.
    /// </summary>
    public async Task<LegalEntityDetailDto> UpdateLegalEntityAsync(long id, UpdateLegalEntityRequest req, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.LegalEntityManage);
        if (string.IsNullOrWhiteSpace(req.RowVersion)) throw new RowVersionRequiredException();
        byte[] rowVersion;
        try { rowVersion = Convert.FromBase64String(req.RowVersion); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "rowVersion không hợp lệ."); }
        var before = await LoadLegalEntityAsync(id) ?? throw new NotFoundException("Pháp nhân", id);
        Require(req.LegalName, "legalName", 255);
        var entityType = (req.EntityType ?? before.EntityType).Trim().ToUpperInvariant();
        if (!EntityTypes.Contains(entityType)) throw ValidationException.For("entityType", $"Một trong: {string.Join(", ", EntityTypes)}.");
        var after = before with
        {
            LegalName = req.LegalName!.Trim(),
            ShortName = Opt(req.ShortName, "shortName", 100),
            TaxCode = Opt(req.TaxCode, "taxCode", 20),
            EnterpriseRegNo = Opt(req.EnterpriseRegNo, "enterpriseRegNo", 50),
            RegisteredAddress = Opt(req.RegisteredAddress, "registeredAddress", 500),
            LegalRepName = Opt(req.LegalRepName, "legalRepName", 150),
            LegalRepTitle = Opt(req.LegalRepTitle, "legalRepTitle", 100),
            EntityType = entityType,
            IsDeveloper = req.IsDeveloper ?? before.IsDeveloper,
            HasForeignInvestment = req.HasForeignInvestment ?? before.HasForeignInvestment,
        };
        var (changedBefore, changedAfter) = Diff(before, after);
        if (changedAfter.Count == 0) return before.ToDto();
        await Db.InTransactionAsync(async () =>
        {
            if (after.TaxCode is not null && after.TaxCode != before.TaxCode && await ScalarAsync<int>(
                    "SELECT COUNT(*) FROM core.LegalEntity WHERE TaxCode = @TaxCode AND Id <> @id AND IsDeleted = 0", new { after.TaxCode, id }) > 0)
                throw new ConflictException("Mã số thuế đã tồn tại.", "CORE_TAX_CODE_DUPLICATE");
            var n = await ExecAsync("""
                UPDATE core.LegalEntity SET LegalName = @LegalName, ShortName = @ShortName, TaxCode = @TaxCode, EnterpriseRegNo = @EnterpriseRegNo,
                    RegisteredAddress = @RegisteredAddress, LegalRepName = @LegalRepName, LegalRepTitle = @LegalRepTitle, EntityType = @EntityType,
                    IsDeveloper = @IsDeveloper, HasForeignInvestment = @HasForeignInvestment, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @Id AND IsDeleted = 0 AND RowVersion = @rowVersion;
                """, new
            {
                after.LegalName, after.ShortName, after.TaxCode, after.EnterpriseRegNo, after.RegisteredAddress, after.LegalRepName, after.LegalRepTitle,
                after.EntityType, after.IsDeveloper, after.HasForeignInvestment, me.UserId, after.Id, rowVersion,
            });
            if (n == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync(changedAfter.ContainsKey("taxCode") ? "UPDATE_TAX_CODE" : "UPDATE", "core.LegalEntity", id, changedBefore, changedAfter, id, ct);
        }, ct: ct);
        return (await LoadLegalEntityAsync(id))!.ToDto();

        static string? Opt(string? value, string field, int max)
        {
            var t = value?.Trim();
            if (string.IsNullOrEmpty(t)) return null;
            if (t.Length > max) throw ValidationException.For(field, $"Tối đa {max} ký tự.");
            return t;
        }
    }

    private static (Dictionary<string, object?> Before, Dictionary<string, object?> After) Diff(LegalEntityRow a, LegalEntityRow b)
    {
        var before = new Dictionary<string, object?>(StringComparer.Ordinal);
        var after = new Dictionary<string, object?>(StringComparer.Ordinal);
        void Add(string name, object? x, object? y) { if (!Equals(x, y)) { before[name] = x; after[name] = y; } }
        Add("legalName", a.LegalName, b.LegalName);
        Add("shortName", a.ShortName, b.ShortName);
        Add("taxCode", a.TaxCode, b.TaxCode);
        Add("enterpriseRegNo", a.EnterpriseRegNo, b.EnterpriseRegNo);
        Add("registeredAddress", a.RegisteredAddress, b.RegisteredAddress);
        Add("legalRepName", a.LegalRepName, b.LegalRepName);
        Add("legalRepTitle", a.LegalRepTitle, b.LegalRepTitle);
        Add("entityType", a.EntityType, b.EntityType);
        Add("isDeveloper", a.IsDeveloper, b.IsDeveloper);
        Add("hasForeignInvestment", a.HasForeignInvestment, b.HasForeignInvestment);
        return (before, after);
    }

    public IReadOnlyList<PermissionDto> ListPermissions()
    {
        permissions.Ensure(PlatformPermissions.RoleView);
        return registry.Permissions.OrderBy(p => p.Code, StringComparer.Ordinal)
            .Select(p => new PermissionDto(p.Code, p.ModuleCode, p.Risk.ToString().ToUpperInvariant(), p.RequiresStepUp, p.AllowedUserTypes, p.HumanOnly,
                p.Description)).ToList();
    }

    public async Task<IReadOnlyList<RoleDto>> ListRolesAsync()
    {
        permissions.Ensure(PlatformPermissions.RoleView);
        var rows = await QueryAsync<(long Id, string RoleCode, string RoleName, string? Description, bool RequiresMfa, string? PermissionCode)>("""
            SELECT r.Id, r.RoleCode, r.RoleName, r.Description, r.RequiresMfa, p.PermissionCode
            FROM core.Role r LEFT JOIN core.RolePermission rp ON rp.RoleId = r.Id LEFT JOIN core.Permission p ON p.Id = rp.PermissionId
            WHERE r.IsDeleted = 0 ORDER BY r.RoleCode, p.PermissionCode;
            """);
        return rows.GroupBy(r => (r.Id, r.RoleCode, r.RoleName, r.Description, r.RequiresMfa))
            .Select(g => new RoleDto(g.Key.Id, g.Key.RoleCode, g.Key.RoleName, g.Key.Description,
                g.Where(x => x.PermissionCode is not null).Select(x => x.PermissionCode!).ToList(), g.Key.RequiresMfa)).ToList();
    }

    /// <summary>ADR-058: whether holders of the role must use two-step sign-in. Audited; takes effect on their next request.</summary>
    public async Task SetRoleMfaRequirementAsync(long id, bool requiresMfa, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.RoleManage);
        await Db.InTransactionAsync(async () =>
        {
            var before = await FirstAsync<bool?>("SELECT RequiresMfa FROM core.Role WITH (UPDLOCK) WHERE Id = @id AND IsDeleted = 0", new { id })
                ?? throw new NotFoundException("Vai trò", id);
            if (before == requiresMfa) return;
            await ExecAsync("UPDATE core.Role SET RequiresMfa = @requiresMfa, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @id;",
                new { id, requiresMfa, me.UserId });
            await audit.WriteAsync("MFA_REQUIREMENT_CHANGED", "core.Role", id, new { RequiresMfa = before }, new { RequiresMfa = requiresMfa }, null, ct);
        }, ct: ct);
    }

    public async Task<long> CreateRoleAsync(CreateRoleRequest req, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.RoleManage);
        Require(req.Code, "code", 50);
        Require(req.Name, "name", 200);
        var catalogue = registry.Permissions.ToDictionary(p => p.Code, StringComparer.Ordinal);
        var codes = req.Permissions.Distinct(StringComparer.Ordinal).ToList();
        if (codes.Count == 0) throw ValidationException.For("permissions", "Vai trò phải có ít nhất một quyền.");
        foreach (var c in codes)
        {
            if (!catalogue.TryGetValue(c, out var p)) throw ValidationException.For("permissions", $"Quyền '{c}' không tồn tại.");
            if (!p.AllowedUserTypes.Split(',').Contains("INTERNAL"))
                throw ValidationException.For("permissions", $"Quyền '{c}' không dành cho người dùng nội bộ (05 §6.1).");
        }
        return await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM core.Role WHERE RoleCode = @Code AND IsDeleted = 0", new { req.Code }) > 0)
                throw new ConflictException("Mã vai trò đã tồn tại.");
            var id = await ScalarAsync<long>("""
                INSERT core.Role (TenantId, RoleCode, RoleName, Description, CreatedBy) OUTPUT inserted.Id
                VALUES (@TenantId, @Code, @Name, @Description, @UserId);
                """, new { me.TenantId, req.Code, req.Name, req.Description, me.UserId });
            var inserted = await ExecAsync("""
                INSERT core.RolePermission (TenantId, RoleId, PermissionId, CreatedBy)
                SELECT @TenantId, @RoleId, p.Id, @UserId FROM core.Permission p WHERE p.PermissionCode IN @Codes;
                """, new { me.TenantId, RoleId = id, Codes = codes, me.UserId });
            if (inserted != codes.Count) throw new InvalidOperationException("Permission catalogue is not synchronised with the database.");
            await audit.WriteAsync("CREATE", "core.Role", id, null, new { req.Code, req.Name, Permissions = codes }, null, ct);
            return id;
        }, ct: ct);
    }

    /// <summary>
    /// ADR-067: rename a role and change its permissions. The code is fixed. Built-in (system) roles are not edited.
    /// A critical permission is never added to a role that people already hold (or are waiting to be granted): that would grant it
    /// without the second administrator's approval (05 §8, SoD #15) – create a new role and assign it instead. Removing permissions
    /// takes effect on the holders' next request (grants are read per request).
    /// </summary>
    public async Task UpdateRoleAsync(long id, UpdateRoleRequest req, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.RoleManage);
        Require(req.Name, "name", 200);
        if (req.Description is { Length: > 500 }) throw ValidationException.For("description", "Mô tả tối đa 500 ký tự.");
        var codes = ValidatePermissions(req.Permissions);
        var critical = registry.Permissions.Where(p => p.Risk == PermissionRisk.Critical).Select(p => p.Code).ToHashSet(StringComparer.Ordinal);
        await Db.InTransactionAsync(async () =>
        {
            var role = await FirstAsync<(string RoleCode, string RoleName, string? Description, bool IsSystem)?>(
                "SELECT RoleCode, RoleName, Description, IsSystem FROM core.Role WITH (UPDLOCK) WHERE Id = @id AND IsDeleted = 0", new { id })
                ?? throw new NotFoundException("Vai trò", id);
            if (role.IsSystem) throw new BusinessRuleException("ROLE_SYSTEM_READONLY", "Không sửa vai trò hệ thống.");
            var before = (await QueryAsync<string>("""
                SELECT p.PermissionCode FROM core.RolePermission rp JOIN core.Permission p ON p.Id = rp.PermissionId WHERE rp.RoleId = @id;
                """, new { id })).ToHashSet(StringComparer.Ordinal);
            var added = codes.Where(c => !before.Contains(c)).ToList();
            var removed = before.Where(c => !codes.Contains(c)).ToList();
            var addedCritical = added.Where(critical.Contains).ToList();
            if (addedCritical.Count > 0 && await ScalarAsync<int>("""
                    SELECT COUNT(*) FROM core.RoleAssignment WHERE RoleId = @id AND IsDeleted = 0 AND Status IN ('ACTIVE','PENDING_APPROVAL');
                    """, new { id }) > 0)
                throw new BusinessRuleException("ROLE_CRITICAL_ADD_WITH_HOLDERS",
                    "Vai trò đang được gán: không thêm quyền trọng yếu vào đây (sẽ bỏ qua bước duyệt hai người). Hãy tạo vai trò mới và gán lại.");
            await ExecAsync("UPDATE core.Role SET RoleName = @Name, Description = @Description, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @id;",
                new { id, req.Name, req.Description, me.UserId });
            if (removed.Count > 0)
                await ExecAsync("""
                    DELETE rp FROM core.RolePermission rp JOIN core.Permission p ON p.Id = rp.PermissionId
                    WHERE rp.RoleId = @id AND p.PermissionCode IN @removed;
                    """, new { id, removed });
            if (added.Count > 0)
            {
                var inserted = await ExecAsync("""
                    INSERT core.RolePermission (TenantId, RoleId, PermissionId, CreatedBy)
                    SELECT @TenantId, @id, p.Id, @UserId FROM core.Permission p WHERE p.PermissionCode IN @added;
                    """, new { me.TenantId, id, added, me.UserId });
                if (inserted != added.Count) throw new InvalidOperationException("Permission catalogue is not synchronised with the database.");
            }
            await audit.WriteAsync("UPDATE", "core.Role", id, new { role.RoleName, role.Description, Permissions = before.Order(StringComparer.Ordinal) },
                new { req.Name, req.Description, Added = added, Removed = removed }, null, ct);
        }, ct: ct);
    }

    private List<string> ValidatePermissions(IReadOnlyList<string>? requested)
    {
        var catalogue = registry.Permissions.ToDictionary(p => p.Code, StringComparer.Ordinal);
        var codes = (requested ?? []).Distinct(StringComparer.Ordinal).ToList();
        if (codes.Count == 0) throw ValidationException.For("permissions", "Vai trò phải có ít nhất một quyền.");
        foreach (var c in codes)
        {
            if (!catalogue.TryGetValue(c, out var p)) throw ValidationException.For("permissions", $"Quyền '{c}' không tồn tại.");
            if (!p.AllowedUserTypes.Split(',').Contains("INTERNAL"))
                throw ValidationException.For("permissions", $"Quyền '{c}' không dành cho người dùng nội bộ (05 §6.1).");
        }
        return codes;
    }

    public async Task<IReadOnlyList<RoleAssignmentDto>> ListAssignmentsAsync(long userId)
    {
        permissions.Ensure(PlatformPermissions.RoleView);
        return (await QueryAsync<RoleAssignmentDto>("""
            SELECT a.Id, a.UserId, a.RoleId, r.RoleCode, a.ScopeJson, a.ValidFrom, a.ValidTo, a.Status, a.ApprovedBy, a.ApprovedAt
            FROM core.RoleAssignment a JOIN core.Role r ON r.Id = a.RoleId
            WHERE a.UserId = @userId AND a.IsDeleted = 0 ORDER BY a.Id;
            """, new { userId })).ToList();
    }

    public async Task<AssignRoleResult> AssignRoleAsync(long userId, AssignRoleRequest req, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.RoleAssignmentManage);
        if (userId == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Không được tự thay đổi phân công vai trò của chính mình (SoD #15).");
        if (req.ValidFrom is { } f && req.ValidTo is { } t && t < f) throw ValidationException.For("validTo", "Ngày kết thúc phải ≥ ngày bắt đầu.");
        var scope = ScopeDocument.Parse(req.ScopeJson);
        return await Db.InTransactionAsync(async () =>
        {
            var userType = await users.GetUserTypeAsync(userId, ct) ?? throw new NotFoundException("Người dùng", userId);
            // SYSTEM = the service account of a partner API key (ADR-069): it gets roles like a person, but human-only and step-up permissions
            // stay closed to it (PermissionChecker), so a key can never approve anything.
            if (userType is not ("INTERNAL" or "SYSTEM")) throw ValidationException.For("userId", "Chỉ gán vai trò nội bộ cho người dùng nội bộ hoặc tài khoản dịch vụ của khoá API.");
            var role = await FirstAsync<(long Id, string RoleCode)?>("SELECT Id, RoleCode FROM core.Role WHERE Id = @RoleId AND IsDeleted = 0",
                new { req.RoleId }) ?? throw new NotFoundException("Vai trò", req.RoleId);
            if (scope.LegalEntityIds is { } les)
            {
                var found = await ScalarAsync<int>("SELECT COUNT(*) FROM core.LegalEntity WHERE Id IN @les AND IsDeleted = 0", new { les });
                if (found != les.Count) throw ValidationException.For("scope", "Phạm vi chứa pháp nhân không tồn tại.");
            }
            var codes = (await QueryAsync<string>("""
                SELECT p.PermissionCode FROM core.RolePermission rp JOIN core.Permission p ON p.Id = rp.PermissionId WHERE rp.RoleId = @RoleId;
                """, new { req.RoleId })).ToHashSet(StringComparer.Ordinal);
            var critical = registry.Permissions.Where(p => p.Risk == PermissionRisk.Critical && codes.Contains(p.Code)).Select(p => p.Code).ToList();
            var status = critical.Count > 0 ? RoleAssignmentStatus.PendingApproval : RoleAssignmentStatus.Active;
            var id = await ScalarAsync<long>("""
                INSERT core.RoleAssignment (TenantId, UserId, RoleId, ScopeJson, ScopeLegalEntityId, ScopeProjectId, ValidFrom, ValidTo, Status, CreatedBy)
                OUTPUT inserted.Id VALUES (@TenantId, @TargetUserId, @RoleId, @ScopeJson, @Le, @Prj, @ValidFrom, @ValidTo, @Status, @UserId);
                """, new { me.TenantId, TargetUserId = userId, req.RoleId, req.ScopeJson, Le = scope.SingleLegalEntityId, Prj = scope.SingleProjectId, req.ValidFrom,
                           req.ValidTo, Status = status, me.UserId });
            await audit.WriteAsync("ASSIGN_ROLE", "core.RoleAssignment", id, null,
                new { userId, req.RoleId, req.ScopeJson, req.ValidFrom, req.ValidTo, Status = status, CriticalPermissions = critical }, null, ct);
            long? instanceId = null;
            if (status == RoleAssignmentStatus.PendingApproval)
                // The person receiving the role never approves it; the assigner is the submitter and is excluded by the engine.
                instanceId = await workflow.SubmitAsync(new WorkflowSubmission(RoleAssignmentWorkflowHandler.DocumentType, id,
                    $"Gán vai trò {role.RoleCode} cho người dùng #{userId}", LegalEntityId: scope.All ? null : scope.SingleLegalEntityId,
                    ExcludedApproverIds: [userId]), ct);
            return new AssignRoleResult(id, status, instanceId);
        }, ct: ct);
    }

    public async Task RevokeAssignmentAsync(long userId, long assignmentId, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.RoleAssignmentManage);
        if (userId == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Không được tự thay đổi phân công vai trò của chính mình (SoD #15).");
        await Db.InTransactionAsync(async () =>
        {
            var status = await FirstAsync<string?>("""
                SELECT Status FROM core.RoleAssignment WITH (UPDLOCK) WHERE Id = @AssignmentId AND UserId = @TargetUserId AND IsDeleted = 0;
                """, new { AssignmentId = assignmentId, TargetUserId = userId }) ?? throw new NotFoundException("Phân công vai trò", assignmentId);
            await ExecAsync("""
                UPDATE core.RoleAssignment SET IsDeleted = 1, Status = CASE WHEN Status = 'PENDING_APPROVAL' THEN 'CANCELLED' ELSE Status END,
                       UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @AssignmentId;
                """, new { AssignmentId = assignmentId, me.UserId });
            if (status == RoleAssignmentStatus.PendingApproval)
                await workflow.WithdrawAsync(RoleAssignmentWorkflowHandler.DocumentType, assignmentId, "Phân công bị thu hồi trước khi được duyệt.", ct);
            await audit.WriteAsync("REVOKE_ROLE", "core.RoleAssignment", assignmentId, new { userId }, null, null, ct);
        }, ct: ct);
    }

    private static void Require(string? value, string field, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) throw ValidationException.For(field, "Bắt buộc nhập.");
        if (value.Length > max) throw ValidationException.For(field, $"Tối đa {max} ký tự.");
    }
}
