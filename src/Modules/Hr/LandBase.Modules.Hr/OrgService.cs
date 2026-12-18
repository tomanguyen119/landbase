using System.Text.RegularExpressions;
using LandBase.Modules.Hr.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Hr;

public sealed record DepartmentInput(long? LegalEntityId, long? ParentDepartmentId, string? DepartmentCode, string? DepartmentName, long? HeadUserId,
    int? SortOrder, bool? IsActive, string? RowVersion = null);
public sealed record PositionInput(string? PositionCode, string? PositionName, string? Description, bool? IsActive, string? RowVersion = null);
public sealed record EmployeeInput(long? UserId, string? EmployeeCode, long? DepartmentId, long? PositionId, long? ManagerUserId, DateOnly? StartDate,
    string? Status, DateOnly? LeftDate, string? RowVersion = null);

public sealed record DepartmentDto(long Id, long LegalEntityId, long? ParentDepartmentId, string DepartmentCode, string DepartmentName, long? HeadUserId,
    string? HeadName, int SortOrder, bool IsActive, int EmployeeCount, string RowVersion);
public sealed record PositionDto(long Id, string PositionCode, string PositionName, string? Description, bool IsActive, int EmployeeCount, string RowVersion);
public sealed record EmployeeDto(long Id, long UserId, string? UserName, string? FullName, string EmployeeCode, long DepartmentId, string DepartmentName,
    long LegalEntityId, long? PositionId, string? PositionName, long? ManagerUserId, string? ManagerName, DateOnly StartDate, string Status, DateOnly? LeftDate,
    string RowVersion);

/// <summary>
/// Organisation chart of M02 slice 1 (ADR-074): departments of a legal entity (tree with a head), the positions catalogue and employee profiles
/// (1–1 with an INTERNAL user: code, department, position, direct manager, start date, ACTIVE / LEFT). Cycles in the department tree and in the
/// manager chain are refused. Nothing is deleted. User names come from <see cref="IUserDirectory"/> (core.AppUser is read only by Identity).
/// Payroll, salary, insurance, tax and personal ID data are out of scope.
/// </summary>
public sealed partial class OrgService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IUserDirectory users, IAuditLog audit)
    : RepositoryBase(db)
{
    public const string DepartmentEntity = "hr.Department";
    public const string PositionEntity = "hr.Position";
    public const string EmployeeEntity = "hr.EmployeeProfile";
    private const int MaxDepth = 64;

    // ------------------------------------------------------------------------------------------------------------ departments

    public async Task<IReadOnlyList<DepartmentDto>> ListDepartmentsAsync(long? legalEntityId, CancellationToken ct = default)
    {
        permissions.Ensure(HrPermissions.OrgView);
        var les = legalEntityId is { } x ? (me.LegalEntityIds.Contains(x) ? [x] : []) : me.LegalEntityIds.ToArray();
        if (les.Length == 0) return [];
        var rows = (await QueryAsync<DeptRow>(DeptSelect + " WHERE d.IsDeleted = 0 AND d.LegalEntityId IN @les ORDER BY d.LegalEntityId, d.SortOrder, d.DepartmentCode;",
            new { les })).ToList();
        var names = await NamesAsync(rows.Select(r => r.HeadUserId), ct);
        return rows.Select(r => r.ToDto(names)).ToList();
    }

    public async Task<DepartmentDto> GetDepartmentAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(HrPermissions.OrgView);
        var r = await LoadDepartmentAsync(id);
        return r.ToDto(await NamesAsync([r.HeadUserId], ct));
    }

    public async Task<DepartmentDto> CreateDepartmentAsync(DepartmentInput r, CancellationToken ct = default)
    {
        permissions.Ensure(HrPermissions.OrgManage);
        var le = r.LegalEntityId is { } x
            ? me.LegalEntityIds.Contains(x) ? x : throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân không thuộc ngữ cảnh làm việc.")
            : me.LegalEntityIds.Count == 1 ? me.LegalEntityIds[0] : throw ValidationException.For("legalEntityId", "Chọn pháp nhân.");
        var code = Code(r.DepartmentCode, "departmentCode");
        var name = Text(r.DepartmentName, "departmentName", 200);
        var sort = r.SortOrder ?? 0;
        await CheckHeadAsync(r.HeadUserId, ct);
        var id = await Db.InTransactionAsync(async () =>
        {
            await LockOrgAsync();
            if (r.ParentDepartmentId is { } parent) await CheckParentAsync(parent, le, null);
            long newId;
            try
            {
                newId = await ScalarAsync<long>("""
                    INSERT INTO hr.Department (TenantId, LegalEntityId, ParentDepartmentId, DepartmentCode, DepartmentName, HeadUserId, SortOrder, IsActive, CreatedBy)
                    VALUES (@TenantId, @le, @ParentDepartmentId, @code, @name, @HeadUserId, @sort, 1, @UserId);
                    SELECT CAST(SCOPE_IDENTITY() AS bigint);
                    """, new { me.TenantId, le, r.ParentDepartmentId, code, name, r.HeadUserId, sort, me.UserId });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException($"Mã phòng ban {code} đã tồn tại trong pháp nhân.", "HR_DEPARTMENT_CODE_EXISTS");
            }
            await audit.WriteAsync("CREATE", DepartmentEntity, newId, after: new { code, name, r.ParentDepartmentId, r.HeadUserId }, legalEntityId: le, ct: ct);
            return newId;
        }, ct: ct);
        return await GetDepartmentAsync(id, ct);
    }

    /// <summary>Name, parent (same legal entity, no cycle), head, order, active flag. The code and the legal entity are fixed.</summary>
    public async Task<DepartmentDto> UpdateDepartmentAsync(long id, DepartmentInput r, CancellationToken ct = default)
    {
        permissions.Ensure(HrPermissions.OrgManage);
        var rv = RowVersion(r.RowVersion);
        var name = Text(r.DepartmentName, "departmentName", 200);
        await CheckHeadAsync(r.HeadUserId, ct);
        await Db.InTransactionAsync(async () =>
        {
            await LockOrgAsync();
            var d = await LoadDepartmentAsync(id);
            var active = r.IsActive ?? d.IsActive;
            var sort = r.SortOrder ?? d.SortOrder;
            if (r.ParentDepartmentId is { } parent) await CheckParentAsync(parent, d.LegalEntityId, id);
            if (d.IsActive && !active)
            {
                if (await ScalarAsync<int>("""
                        SELECT (SELECT COUNT(*) FROM hr.Department WHERE ParentDepartmentId = @id AND IsActive = 1 AND IsDeleted = 0)
                             + (SELECT COUNT(*) FROM hr.EmployeeProfile WHERE DepartmentId = @id AND Status = 'ACTIVE' AND IsDeleted = 0);
                        """, new { id }) > 0)
                    throw new BusinessRuleException("HR_DEPARTMENT_IN_USE", "Phòng ban còn phòng ban con hoặc nhân viên đang làm việc; chuyển họ trước khi ngừng.");
            }
            if (await ExecAsync("""
                    UPDATE hr.Department SET DepartmentName = @name, ParentDepartmentId = @ParentDepartmentId, HeadUserId = @HeadUserId, SortOrder = @sort,
                        IsActive = @active, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND IsDeleted = 0 AND CAST(RowVersion AS bigint) = @rv;
                    """, new { name, r.ParentDepartmentId, r.HeadUserId, sort, active, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("UPDATE", DepartmentEntity, id,
                before: new { d.DepartmentName, d.ParentDepartmentId, d.HeadUserId, d.SortOrder, d.IsActive },
                after: new { DepartmentName = name, r.ParentDepartmentId, r.HeadUserId, SortOrder = sort, IsActive = active }, legalEntityId: d.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetDepartmentAsync(id, ct);
    }

    /// <summary>Parent exists, is active, belongs to the same legal entity, and is not the department itself or one of its descendants.</summary>
    private async Task CheckParentAsync(long parentId, long legalEntityId, long? selfId)
    {
        var p = await FirstAsync<(long LegalEntityId, bool IsActive)?>(
            "SELECT LegalEntityId, IsActive FROM hr.Department WHERE Id = @parentId AND IsDeleted = 0", new { parentId });
        if (p is null || p.Value.LegalEntityId != legalEntityId || !p.Value.IsActive)
            throw new BusinessRuleException("HR_DEPARTMENT_PARENT_INVALID", "Phòng ban cấp trên phải đang hoạt động và cùng pháp nhân.");
        if (selfId is not { } self) return;
        // Ancestors of the new parent (including itself): the department must not be among them.
        var ancestors = await QueryAsync<long>("""
            WITH a AS (
                SELECT Id, ParentDepartmentId, 0 AS Depth FROM hr.Department WHERE Id = @parentId
                UNION ALL
                SELECT d.Id, d.ParentDepartmentId, a.Depth + 1 FROM hr.Department d JOIN a ON d.Id = a.ParentDepartmentId WHERE a.Depth < @MaxDepth)
            SELECT Id FROM a OPTION (MAXRECURSION 100);
            """, new { parentId, MaxDepth });
        if (ancestors.Contains(self))
            throw new BusinessRuleException("HR_DEPARTMENT_CYCLE", "Không thể đặt phòng ban dưới chính nó hoặc phòng ban con của nó.");
    }

    private async Task CheckHeadAsync(long? headUserId, CancellationToken ct)
    {
        if (headUserId is { } h && !await IsActiveInternalAsync(h, ct))
            throw new BusinessRuleException("HR_USER_INVALID", "Trưởng phòng phải là người dùng nội bộ đang hoạt động.");
    }

    private async Task<DeptRow> LoadDepartmentAsync(long id)
    {
        var d = await FirstAsync<DeptRow>(DeptSelect + " WHERE d.Id = @id AND d.IsDeleted = 0;", new { id });
        // A department of a legal entity outside the working context does not exist for the caller.
        return d is not null && me.LegalEntityIds.Contains(d.LegalEntityId) ? d : throw new NotFoundException("Phòng ban", id);
    }

    private const string DeptSelect = """
        SELECT d.Id, d.LegalEntityId, d.ParentDepartmentId, d.DepartmentCode, d.DepartmentName, d.HeadUserId, d.SortOrder, d.IsActive,
               (SELECT COUNT(*) FROM hr.EmployeeProfile e WHERE e.DepartmentId = d.Id AND e.Status = 'ACTIVE' AND e.IsDeleted = 0) AS EmployeeCount,
               CONVERT(varchar(20), CAST(d.RowVersion AS bigint)) AS RowVersion
        FROM hr.Department d
        """;

    private sealed record DeptRow(long Id, long LegalEntityId, long? ParentDepartmentId, string DepartmentCode, string DepartmentName, long? HeadUserId,
        int SortOrder, bool IsActive, int EmployeeCount, string RowVersion)
    {
        public DepartmentDto ToDto(IReadOnlyDictionary<long, DirectoryUser> n) => new(Id, LegalEntityId, ParentDepartmentId, DepartmentCode, DepartmentName,
            HeadUserId, HeadUserId is { } h && n.TryGetValue(h, out var u) ? u.FullName : null, SortOrder, IsActive, EmployeeCount, RowVersion);
    }

    // ------------------------------------------------------------------------------------------------------------ positions

    public async Task<IReadOnlyList<PositionDto>> ListPositionsAsync(CancellationToken ct = default)
    {
        permissions.Ensure(HrPermissions.OrgView);
        return (await QueryAsync<PositionDto>(PosSelect + " WHERE p.IsDeleted = 0 ORDER BY p.PositionCode;")).ToList();
    }

    public async Task<PositionDto> CreatePositionAsync(PositionInput r, CancellationToken ct = default)
    {
        permissions.Ensure(HrPermissions.OrgManage);
        var code = Code(r.PositionCode, "positionCode");
        var name = Text(r.PositionName, "positionName", 200);
        var desc = Optional(r.Description, "description", 500);
        var id = await Db.InTransactionAsync(async () =>
        {
            long newId;
            try
            {
                newId = await ScalarAsync<long>("""
                    INSERT INTO hr.Position (TenantId, PositionCode, PositionName, Description, IsActive, CreatedBy)
                    OUTPUT inserted.Id VALUES (@TenantId, @code, @name, @desc, 1, @UserId);
                    """, new { me.TenantId, code, name, desc, me.UserId });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException($"Mã chức danh {code} đã tồn tại.", "HR_POSITION_CODE_EXISTS");
            }
            await audit.WriteAsync("CREATE", PositionEntity, newId, after: new { code, name }, ct: ct);
            return newId;
        }, ct: ct);
        return await GetPositionAsync(id);
    }

    public async Task<PositionDto> UpdatePositionAsync(long id, PositionInput r, CancellationToken ct = default)
    {
        permissions.Ensure(HrPermissions.OrgManage);
        var rv = RowVersion(r.RowVersion);
        var name = Text(r.PositionName, "positionName", 200);
        var desc = Optional(r.Description, "description", 500);
        var p = await GetPositionAsync(id);
        var active = r.IsActive ?? p.IsActive;
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE hr.Position SET PositionName = @name, Description = @desc, IsActive = @active, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND IsDeleted = 0 AND CAST(RowVersion AS bigint) = @rv;
                    """, new { name, desc, active, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("UPDATE", PositionEntity, id, before: new { p.PositionName, p.Description, p.IsActive },
                after: new { PositionName = name, Description = desc, IsActive = active }, ct: ct);
        }, ct: ct);
        return await GetPositionAsync(id);
    }

    private async Task<PositionDto> GetPositionAsync(long id)
    {
        permissions.Ensure(HrPermissions.OrgView);
        return await FirstAsync<PositionDto>(PosSelect + " WHERE p.Id = @id AND p.IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Chức danh", id);
    }

    private const string PosSelect = """
        SELECT p.Id, p.PositionCode, p.PositionName, p.Description, p.IsActive,
               (SELECT COUNT(*) FROM hr.EmployeeProfile e WHERE e.PositionId = p.Id AND e.Status = 'ACTIVE' AND e.IsDeleted = 0) AS EmployeeCount,
               CONVERT(varchar(20), CAST(p.RowVersion AS bigint)) AS RowVersion
        FROM hr.Position p
        """;

    // ------------------------------------------------------------------------------------------------------------ employees

    public async Task<PagedResult<EmployeeDto>> ListEmployeesAsync(long? departmentId, string? status, long? managerUserId, string? q, int page, int pageSize,
        CancellationToken ct = default)
    {
        permissions.Ensure(HrPermissions.OrgView);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var les = me.LegalEntityIds.ToArray();
        if (les.Length == 0) return new PagedResult<EmployeeDto>([], page, pageSize, 0);
        var st = string.IsNullOrWhiteSpace(status) ? null : status.Trim().ToUpperInvariant();
        var p = new { les, departmentId, st, managerUserId, search = Like(q), skip = (page - 1) * pageSize, size = pageSize };
        const string where = """
             WHERE e.IsDeleted = 0 AND d.LegalEntityId IN @les AND (@departmentId IS NULL OR e.DepartmentId = @departmentId)
               AND (@st IS NULL OR e.Status = @st) AND (@managerUserId IS NULL OR e.ManagerUserId = @managerUserId)
               AND (@search IS NULL OR e.EmployeeCode LIKE @search)
            """;
        var total = await ScalarAsync<long>("SELECT COUNT(*) FROM hr.EmployeeProfile e JOIN hr.Department d ON d.Id = e.DepartmentId" + where, p);
        var rows = (await QueryAsync<EmpRow>(EmpSelect + where + " ORDER BY e.EmployeeCode OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", p)).ToList();
        var names = await NamesAsync(rows.SelectMany(r => new long?[] { r.UserId, r.ManagerUserId }), ct);
        return new PagedResult<EmployeeDto>(rows.Select(r => r.ToDto(names)).ToList(), page, pageSize, total);
    }

    public async Task<EmployeeDto> GetEmployeeAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(HrPermissions.OrgView);
        var r = await LoadEmployeeAsync(id);
        return r.ToDto(await NamesAsync([r.UserId, r.ManagerUserId], ct));
    }

    public async Task<EmployeeDto> CreateEmployeeAsync(EmployeeInput r, CancellationToken ct = default)
    {
        permissions.Ensure(HrPermissions.OrgManage);
        var userId = r.UserId ?? throw ValidationException.For("userId", "Chọn người dùng.");
        var code = Code(r.EmployeeCode, "employeeCode");
        var start = r.StartDate ?? throw ValidationException.For("startDate", "Bắt buộc.");
        if (!await IsActiveInternalAsync(userId, ct))
            throw new BusinessRuleException("HR_USER_INVALID", "Hồ sơ nhân viên chỉ gắn với người dùng nội bộ đang hoạt động.");
        await CheckManagerUserAsync(userId, r.ManagerUserId, ct);
        var id = await Db.InTransactionAsync(async () =>
        {
            await LockOrgAsync();
            var dept = await TargetDepartmentAsync(r.DepartmentId);
            await CheckPositionAsync(r.PositionId);
            await CheckManagerChainAsync(userId, r.ManagerUserId);
            long newId;
            try
            {
                newId = await ScalarAsync<long>("""
                    INSERT INTO hr.EmployeeProfile (TenantId, UserId, EmployeeCode, DepartmentId, PositionId, ManagerUserId, StartDate, Status, CreatedBy)
                    OUTPUT inserted.Id
                    VALUES (@TenantId, @employeeUserId, @code, @DepartmentId, @PositionId, @ManagerUserId, @start, 'ACTIVE', @UserId);
                    """, new { me.TenantId, employeeUserId = userId, code, r.DepartmentId, r.PositionId, r.ManagerUserId, start, me.UserId });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException("Người dùng đã có hồ sơ nhân viên hoặc mã nhân viên đã tồn tại.", "HR_EMPLOYEE_EXISTS");
            }
            await audit.WriteAsync("CREATE", EmployeeEntity, newId, after: new { userId, code, r.DepartmentId, r.PositionId, r.ManagerUserId, start },
                legalEntityId: dept, ct: ct);
            return newId;
        }, ct: ct);
        return await GetEmployeeAsync(id, ct);
    }

    /// <summary>Code, department, position, direct manager (no cycle), start date, status (LEFT needs the leaving date). The user is fixed.</summary>
    public async Task<EmployeeDto> UpdateEmployeeAsync(long id, EmployeeInput r, CancellationToken ct = default)
    {
        permissions.Ensure(HrPermissions.OrgManage);
        var rv = RowVersion(r.RowVersion);
        var code = Code(r.EmployeeCode, "employeeCode");
        var start = r.StartDate ?? throw ValidationException.For("startDate", "Bắt buộc.");
        var status = string.IsNullOrWhiteSpace(r.Status) ? "ACTIVE" : r.Status.Trim().ToUpperInvariant();
        if (status is not ("ACTIVE" or "LEFT")) throw ValidationException.For("status", "ACTIVE hoặc LEFT.");
        DateOnly? left = status == "LEFT" ? r.LeftDate ?? throw ValidationException.For("leftDate", "Nhập ngày nghỉ việc.") : null;
        if (left is { } l && l < start)
            throw ValidationException.For("leftDate", "Ngày nghỉ việc không trước ngày vào làm.");
        var e = await GetEmployeeAsync(id, ct);
        await CheckManagerUserAsync(e.UserId, r.ManagerUserId, ct);
        await Db.InTransactionAsync(async () =>
        {
            await LockOrgAsync();
            var dept = await TargetDepartmentAsync(r.DepartmentId, keep: r.DepartmentId == e.DepartmentId);
            await CheckPositionAsync(r.PositionId, keep: r.PositionId == e.PositionId);
            await CheckManagerChainAsync(e.UserId, r.ManagerUserId);
            try
            {
                if (await ExecAsync("""
                        UPDATE hr.EmployeeProfile SET EmployeeCode = @code, DepartmentId = @DepartmentId, PositionId = @PositionId, ManagerUserId = @ManagerUserId,
                            StartDate = @start, Status = @status, LeftDate = @left, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @id AND IsDeleted = 0 AND CAST(RowVersion AS bigint) = @rv;
                        """, new { code, r.DepartmentId, r.PositionId, r.ManagerUserId, start, status, left, me.UserId, id, rv }) == 0)
                    throw new ConcurrencyConflictException();
            }
            catch (SqlException ex) when (ex.Number is 2601 or 2627)
            {
                throw new ConflictException($"Mã nhân viên {code} đã tồn tại.", "HR_EMPLOYEE_EXISTS");
            }
            await audit.WriteAsync("UPDATE", EmployeeEntity, id,
                before: new { e.EmployeeCode, e.DepartmentId, e.PositionId, e.ManagerUserId, e.StartDate, e.Status, e.LeftDate },
                after: new { EmployeeCode = code, r.DepartmentId, r.PositionId, r.ManagerUserId, StartDate = start, Status = status, LeftDate = left },
                legalEntityId: dept, ct: ct);
        }, ct: ct);
        return await GetEmployeeAsync(id, ct);
    }

    /// <summary>The department exists in the working context and is active (an unchanged department may have been deactivated since). Returns its legal entity.</summary>
    private async Task<long> TargetDepartmentAsync(long? departmentId, bool keep = false)
    {
        var id = departmentId ?? throw ValidationException.For("departmentId", "Chọn phòng ban.");
        var d = await FirstAsync<(long LegalEntityId, bool IsActive)?>("SELECT LegalEntityId, IsActive FROM hr.Department WHERE Id = @id AND IsDeleted = 0", new { id });
        if (d is null || !me.LegalEntityIds.Contains(d.Value.LegalEntityId) || (!keep && !d.Value.IsActive))
            throw new BusinessRuleException("HR_DEPARTMENT_INVALID", "Phòng ban không tồn tại, đã ngừng hoặc không thuộc ngữ cảnh làm việc.");
        return d.Value.LegalEntityId;
    }

    private async Task CheckPositionAsync(long? positionId, bool keep = false)
    {
        if (positionId is not { } id) return;
        var active = await FirstAsync<bool?>("SELECT IsActive FROM hr.Position WHERE Id = @id AND IsDeleted = 0", new { id });
        if (active is null || (!keep && active == false))
            throw new BusinessRuleException("HR_POSITION_INVALID", "Chức danh không tồn tại hoặc đã ngừng.");
    }

    private async Task CheckManagerUserAsync(long userId, long? managerUserId, CancellationToken ct)
    {
        if (managerUserId is not { } m) return;
        if (m == userId) throw new BusinessRuleException("HR_MANAGER_CYCLE", "Nhân viên không là quản lý trực tiếp của chính mình.");
        if (!await IsActiveInternalAsync(m, ct))
            throw new BusinessRuleException("HR_USER_INVALID", "Quản lý trực tiếp phải là người dùng nội bộ đang hoạt động.");
    }

    /// <summary>Walking up from the new manager through their own managers must not reach the employee.</summary>
    private async Task CheckManagerChainAsync(long userId, long? managerUserId)
    {
        if (managerUserId is not { } m) return;
        var chain = await QueryAsync<long>("""
            WITH c AS (
                SELECT CAST(@m AS bigint) AS UserId, 0 AS Depth
                UNION ALL
                SELECT e.ManagerUserId, c.Depth + 1 FROM hr.EmployeeProfile e JOIN c ON e.UserId = c.UserId
                WHERE e.IsDeleted = 0 AND e.ManagerUserId IS NOT NULL AND c.Depth < @MaxDepth)
            SELECT UserId FROM c OPTION (MAXRECURSION 100);
            """, new { m, MaxDepth });
        if (chain.Contains(userId))
            throw new BusinessRuleException("HR_MANAGER_CYCLE", "Quản lý trực tiếp tạo vòng lặp trong chuỗi quản lý.");
    }

    private async Task<EmpRow> LoadEmployeeAsync(long id)
    {
        var e = await FirstAsync<EmpRow>(EmpSelect + " WHERE e.Id = @id AND e.IsDeleted = 0;", new { id });
        return e is not null && me.LegalEntityIds.Contains(e.LegalEntityId) ? e : throw new NotFoundException("Hồ sơ nhân viên", id);
    }

    private const string EmpSelect = """
        SELECT e.Id, e.UserId, e.EmployeeCode, e.DepartmentId, d.DepartmentName, d.LegalEntityId, e.PositionId, p.PositionName, e.ManagerUserId,
               e.StartDate, e.Status, e.LeftDate, CONVERT(varchar(20), CAST(e.RowVersion AS bigint)) AS RowVersion
        FROM hr.EmployeeProfile e JOIN hr.Department d ON d.Id = e.DepartmentId LEFT JOIN hr.Position p ON p.Id = e.PositionId
        """;

    private sealed record EmpRow(long Id, long UserId, string EmployeeCode, long DepartmentId, string DepartmentName, long LegalEntityId, long? PositionId,
        string? PositionName, long? ManagerUserId, DateOnly StartDate, string Status, DateOnly? LeftDate, string RowVersion)
    {
        public EmployeeDto ToDto(IReadOnlyDictionary<long, DirectoryUser> n)
        {
            var u = n.GetValueOrDefault(UserId);
            var m = ManagerUserId is { } mid ? n.GetValueOrDefault(mid) : null;
            return new(Id, UserId, u?.UserName, u?.FullName, EmployeeCode, DepartmentId, DepartmentName, LegalEntityId, PositionId, PositionName, ManagerUserId,
                m?.FullName, StartDate, Status, LeftDate, RowVersion);
        }
    }

    // ------------------------------------------------------------------------------------------------------------ helpers

    /// <summary>Org-chart changes of a tenant are serialised, so two concurrent moves cannot together close a cycle.</summary>
    private Task LockOrgAsync() =>
        ExecAsync("EXEC sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;",
            new { res = $"hr.org:{me.TenantId}" });

    private async Task<bool> IsActiveInternalAsync(long userId, CancellationToken ct) =>
        (await users.GetUsersAsync([userId], ct)).SingleOrDefault() is { UserType: "INTERNAL", IsActive: true };

    private async Task<IReadOnlyDictionary<long, DirectoryUser>> NamesAsync(IEnumerable<long?> ids, CancellationToken ct)
    {
        var list = ids.Where(x => x is not null).Select(x => x!.Value).Distinct().ToList();
        return list.Count == 0 ? new Dictionary<long, DirectoryUser>() : (await users.GetUsersAsync(list, ct)).ToDictionary(u => u.Id);
    }

    private static string Text(string? value, string field, int max)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0 || text.Length > max) throw ValidationException.For(field, $"Bắt buộc, tối đa {max} ký tự.");
        return text;
    }

    private static string? Optional(string? value, string field, int max)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (text.Length > max) throw ValidationException.For(field, $"Tối đa {max} ký tự.");
        return text;
    }

    private static string Code(string? value, string field)
    {
        var v = (value ?? "").Trim().ToUpperInvariant();
        if (!CodePattern().IsMatch(v)) throw ValidationException.For(field, "Mã 2–50 ký tự: chữ in hoa, số, '_', '-', '.'.");
        return v;
    }

    internal static long RowVersion(string? value) =>
        long.TryParse(value, out var v) ? v : string.IsNullOrWhiteSpace(value) ? throw new RowVersionRequiredException()
            : throw ValidationException.For("rowVersion", "rowVersion không hợp lệ.");

    [GeneratedRegex("^[A-Z0-9][A-Z0-9_.-]{1,49}$")]
    private static partial Regex CodePattern();
}

/// <summary>Reporting lines for the workflow approver types DEPARTMENT_HEAD / DIRECT_MANAGER (ADR-074). Tenant-wide (hr tables are tenant-RLS):
/// the approver acting on a later step may work in another legal entity context than the submitter's department.</summary>
public sealed class OrgReportingLines(IDbSession db) : RepositoryBase(db), IOrgReportingLines
{
    /// <summary>The submitter's manager, unless the manager's own profile says they have LEFT.</summary>
    public Task<long?> DirectManagerOfAsync(long userId, CancellationToken ct = default) =>
        FirstAsync<long?>("""
            SELECT e.ManagerUserId FROM hr.EmployeeProfile e
            WHERE e.UserId = @userId AND e.Status = 'ACTIVE' AND e.IsDeleted = 0 AND e.ManagerUserId IS NOT NULL
              AND NOT EXISTS (SELECT 1 FROM hr.EmployeeProfile m WHERE m.UserId = e.ManagerUserId AND m.IsDeleted = 0 AND m.Status = 'LEFT');
            """, new { userId });

    /// <summary>Head of the submitter's active department, unless the head's own profile says they have LEFT. No escalation to the parent
    /// department (BQ in ADR-074): a submitter who heads their own department resolves to themselves, whom the engine excludes (WF_NO_APPROVER).</summary>
    public Task<long?> DepartmentHeadOfAsync(long userId, CancellationToken ct = default) =>
        FirstAsync<long?>("""
            SELECT d.HeadUserId FROM hr.EmployeeProfile e JOIN hr.Department d ON d.Id = e.DepartmentId
            WHERE e.UserId = @userId AND e.Status = 'ACTIVE' AND e.IsDeleted = 0 AND d.IsDeleted = 0 AND d.IsActive = 1 AND d.HeadUserId IS NOT NULL
              AND NOT EXISTS (SELECT 1 FROM hr.EmployeeProfile h WHERE h.UserId = d.HeadUserId AND h.IsDeleted = 0 AND h.Status = 'LEFT');
            """, new { userId });
}

/// <summary>Departments for targeted sharing (ADR-096): the user's department (ACTIVE profile) and the tenant's active departments.</summary>
public sealed class DepartmentDirectory(IDbSession db) : RepositoryBase(db), IDepartmentDirectory
{
    public async Task<IReadOnlyList<long>> DepartmentIdsOfAsync(long userId, CancellationToken ct = default) =>
        (await QueryAsync<long>("""
            SELECT e.DepartmentId FROM hr.EmployeeProfile e JOIN hr.Department d ON d.Id = e.DepartmentId AND d.IsDeleted = 0
            WHERE e.UserId = @userId AND e.Status = 'ACTIVE' AND e.IsDeleted = 0;
            """, new { userId })).ToList();

    public async Task<IReadOnlyList<AudienceOption>> ActiveDepartmentsAsync(CancellationToken ct = default) =>
        (await QueryAsync<AudienceOption>("""
            SELECT Id, DepartmentCode AS Code, DepartmentName AS Name FROM hr.Department WHERE IsDeleted = 0 AND IsActive = 1 ORDER BY DepartmentName;
            """)).ToList();
}
