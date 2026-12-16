using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Authorization;

public sealed record CreateLegalEntityRequest(string Code, string LegalName, string EntityType, string? ShortName, string? TaxCode, bool IsDeveloper);
public sealed record LegalEntityDto(long Id, string LegalEntityCode, string LegalName, string? ShortName, string? TaxCode, string EntityType,
    bool IsDeveloper, string Status);
public sealed record CreateRoleRequest(string Code, string Name, string? Description, IReadOnlyList<string> Permissions);
public sealed record RoleDto(long Id, string RoleCode, string RoleName, string? Description, IReadOnlyList<string> Permissions);
public sealed record PermissionDto(string PermissionCode, string ModuleCode, string Risk, bool RequiresStepUp, string AllowedUserTypes, bool HumanOnly,
    string? Description);
public sealed record AssignRoleRequest(long RoleId, string ScopeJson, DateOnly? ValidFrom, DateOnly? ValidTo);
public sealed record RoleAssignmentDto(long Id, long UserId, long RoleId, string RoleCode, string ScopeJson, DateOnly? ValidFrom, DateOnly? ValidTo);

/// <summary>
/// Legal entities, roles and role assignments (06 §3.2). Every change is audited. Rules enforced here:
/// a role contains only catalogued permissions meant for internal users; nobody changes their own role assignments (SoD #15);
/// a scope is validated (05 §3.1) and its legal entities must exist in the tenant.
/// Not yet: approval workflow for roles holding critical permissions (comes with the workflow engine) and the
/// "assigner's scope must cover the assigned scope" check (comes with the Scope Resolver).
/// </summary>
public sealed class AccessAdministration(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IAuditLog audit, IModuleRegistry registry,
    IUserDirectory users)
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
        var rows = await QueryAsync<(long Id, string RoleCode, string RoleName, string? Description, string? PermissionCode)>("""
            SELECT r.Id, r.RoleCode, r.RoleName, r.Description, p.PermissionCode
            FROM core.Role r LEFT JOIN core.RolePermission rp ON rp.RoleId = r.Id LEFT JOIN core.Permission p ON p.Id = rp.PermissionId
            WHERE r.IsDeleted = 0 ORDER BY r.RoleCode, p.PermissionCode;
            """);
        return rows.GroupBy(r => (r.Id, r.RoleCode, r.RoleName, r.Description))
            .Select(g => new RoleDto(g.Key.Id, g.Key.RoleCode, g.Key.RoleName, g.Key.Description,
                g.Where(x => x.PermissionCode is not null).Select(x => x.PermissionCode!).ToList())).ToList();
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

    public async Task<IReadOnlyList<RoleAssignmentDto>> ListAssignmentsAsync(long userId)
    {
        permissions.Ensure(PlatformPermissions.RoleView);
        return (await QueryAsync<RoleAssignmentDto>("""
            SELECT a.Id, a.UserId, a.RoleId, r.RoleCode, a.ScopeJson, a.ValidFrom, a.ValidTo
            FROM core.RoleAssignment a JOIN core.Role r ON r.Id = a.RoleId
            WHERE a.UserId = @userId AND a.IsDeleted = 0 ORDER BY a.Id;
            """, new { userId })).ToList();
    }

    public async Task<long> AssignRoleAsync(long userId, AssignRoleRequest req, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.RoleAssignmentManage);
        if (userId == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Không được tự thay đổi phân công vai trò của chính mình (SoD #15).");
        if (req.ValidFrom is { } f && req.ValidTo is { } t && t < f) throw ValidationException.For("validTo", "Ngày kết thúc phải ≥ ngày bắt đầu.");
        var scope = ScopeDocument.Parse(req.ScopeJson);
        return await Db.InTransactionAsync(async () =>
        {
            var userType = await users.GetUserTypeAsync(userId, ct) ?? throw new NotFoundException("Người dùng", userId);
            if (userType != "INTERNAL") throw ValidationException.For("userId", "Chỉ gán vai trò nội bộ cho người dùng nội bộ.");
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM core.Role WHERE Id = @RoleId AND IsDeleted = 0", new { req.RoleId }) == 0)
                throw new NotFoundException("Vai trò", req.RoleId);
            if (scope.LegalEntityIds is { } les)
            {
                var found = await ScalarAsync<int>("SELECT COUNT(*) FROM core.LegalEntity WHERE Id IN @les AND IsDeleted = 0", new { les });
                if (found != les.Count) throw ValidationException.For("scope", "Phạm vi chứa pháp nhân không tồn tại.");
            }
            var id = await ScalarAsync<long>("""
                INSERT core.RoleAssignment (TenantId, UserId, RoleId, ScopeJson, ScopeLegalEntityId, ScopeProjectId, ValidFrom, ValidTo, CreatedBy)
                OUTPUT inserted.Id VALUES (@TenantId, @TargetUserId, @RoleId, @ScopeJson, @Le, @Prj, @ValidFrom, @ValidTo, @UserId);
                """, new { me.TenantId, TargetUserId = userId, req.RoleId, req.ScopeJson, Le = scope.SingleLegalEntityId, Prj = scope.SingleProjectId, req.ValidFrom,
                           req.ValidTo, me.UserId });
            await audit.WriteAsync("ASSIGN_ROLE", "core.RoleAssignment", id, null, new { userId, req.RoleId, req.ScopeJson, req.ValidFrom, req.ValidTo },
                null, ct);
            return id;
        }, ct: ct);
    }

    public async Task RevokeAssignmentAsync(long userId, long assignmentId, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.RoleAssignmentManage);
        if (userId == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Không được tự thay đổi phân công vai trò của chính mình (SoD #15).");
        await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE core.RoleAssignment SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @AssignmentId AND UserId = @TargetUserId AND IsDeleted = 0;
                """, new { AssignmentId = assignmentId, TargetUserId = userId, me.UserId });
            if (n == 0) throw new NotFoundException("Phân công vai trò", assignmentId);
            await audit.WriteAsync("REVOKE_ROLE", "core.RoleAssignment", assignmentId, new { userId }, null, null, ct);
        }, ct: ct);
    }

    private static void Require(string? value, string field, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) throw ValidationException.For(field, "Bắt buộc nhập.");
        if (value.Length > max) throw ValidationException.For(field, $"Tối đa {max} ký tự.");
    }
}
