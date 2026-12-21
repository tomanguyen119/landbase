using System.Text.RegularExpressions;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Authorization;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Project;

public static class ProjectCatalog
{
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal)
        { "RESIDENTIAL_APARTMENT", "LANDED_HOUSING", "LAND_PLOTS", "MIXED_USE", "RESORT", "COMMERCIAL", "INDUSTRIAL", "OTHER" };
    public static readonly IReadOnlySet<string> Statuses = new HashSet<string>(StringComparer.Ordinal)
        { "PLANNING", "PRE_DEVELOPMENT", "UNDER_CONSTRUCTION", "SELLING", "HANDING_OVER", "COMPLETED", "SUSPENDED", "CANCELLED" };
    /// <summary>No transition leaves these (the full project lifecycle is BQ-76).</summary>
    public static readonly IReadOnlySet<string> TerminalStatuses = new HashSet<string>(StringComparer.Ordinal) { "COMPLETED", "CANCELLED" };

    /// <summary>Rule code of a tenant's own project status machine (ADR-113); absent → <see cref="StandardTransitions"/>.</summary>
    public const string TransitionsRule = "PRJ_STATUS_TRANSITIONS";

    /// <summary>
    /// ADR-113 (audit A02): standard project status machine, server-enforced. Construction and selling overlap in practice (off-plan sales), so
    /// both directions between them are allowed; COMPLETED only after HANDING_OVER; a project handing over is not cancelled (contracts handed
    /// over); SUSPENDED returns to any working status. An enterprise with another practice (leasing, brokerage, land plots…) configures
    /// <see cref="TransitionsRule"/>; COMPLETED / CANCELLED stay terminal whatever is configured. Conditions on a move (e.g. no open obligation
    /// before COMPLETED) are not invented here – open business question.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> StandardTransitions = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
    {
        ["PLANNING"] = Set("PRE_DEVELOPMENT", "SUSPENDED", "CANCELLED"),
        ["PRE_DEVELOPMENT"] = Set("PLANNING", "UNDER_CONSTRUCTION", "SELLING", "SUSPENDED", "CANCELLED"),
        ["UNDER_CONSTRUCTION"] = Set("SELLING", "HANDING_OVER", "SUSPENDED", "CANCELLED"),
        ["SELLING"] = Set("UNDER_CONSTRUCTION", "HANDING_OVER", "SUSPENDED", "CANCELLED"),
        ["HANDING_OVER"] = Set("SELLING", "COMPLETED", "SUSPENDED"),
        ["SUSPENDED"] = Set("PLANNING", "PRE_DEVELOPMENT", "UNDER_CONSTRUCTION", "SELLING", "HANDING_OVER", "CANCELLED"),
    };

    private static IReadOnlySet<string> Set(params string[] s) => new HashSet<string>(s, StringComparer.Ordinal);

    /// <summary>Value schema of <see cref="TransitionsRule"/>: {"transitions": {"FROM": ["TO", …], …}} with codes of <see cref="Statuses"/>.</summary>
    public const string TransitionsSchema = """
        {"type":"object","required":["transitions"],"properties":{"transitions":{"type":"object","additionalProperties":{"type":"array","items":{"type":"string"}}}}}
        """;

    /// <summary>The configured machine (JSON of the rule) or the standard one; terminal statuses never have targets, unknown codes are ignored.</summary>
    public static IReadOnlyDictionary<string, IReadOnlySet<string>> Transitions(string? ruleValueJson)
    {
        if (string.IsNullOrWhiteSpace(ruleValueJson)) return StandardTransitions;
        using var doc = System.Text.Json.JsonDocument.Parse(ruleValueJson);
        var map = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        if (doc.RootElement.TryGetProperty("transitions", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.Object)
            foreach (var from in t.EnumerateObject())
            {
                if (!Statuses.Contains(from.Name) || TerminalStatuses.Contains(from.Name) || from.Value.ValueKind != System.Text.Json.JsonValueKind.Array) continue;
                map[from.Name] = from.Value.EnumerateArray().Where(x => x.ValueKind == System.Text.Json.JsonValueKind.String)
                    .Select(x => x.GetString()!).Where(x => Statuses.Contains(x) && x != from.Name).ToHashSet(StringComparer.Ordinal);
            }
        return map;
    }

    public static IReadOnlyList<string> TargetsFrom(IReadOnlyDictionary<string, IReadOnlySet<string>> machine, string from) =>
        TerminalStatuses.Contains(from) || !machine.TryGetValue(from, out var to) ? [] : Statuses.Where(to.Contains).ToList();
    public static readonly IReadOnlySet<string> PhaseStatuses = new HashSet<string>(StringComparer.Ordinal) { "PLANNED", "ACTIVE", "COMPLETED", "CANCELLED" };
    public static readonly IReadOnlySet<string> SubdivisionTypes = new HashSet<string>(StringComparer.Ordinal)
        { "ZONE", "BLOCK", "TOWER", "STREET", "FLOOR_GROUP", "OTHER" };

    private static readonly Regex CodePattern = new("^[A-Z0-9][A-Z0-9_.-]{0,49}$", RegexOptions.CultureInvariant);
    private static readonly Regex RolePattern = new("^[A-Z][A-Z0-9_]{1,49}$", RegexOptions.CultureInvariant);

    /// <summary>Business codes are upper-cased; letters, digits, '_', '.', '-' (max 50).</summary>
    public static string Code(string? value, string field)
    {
        var code = (value ?? "").Trim().ToUpperInvariant();
        if (!CodePattern.IsMatch(code)) throw ValidationException.For(field, "Mã chỉ gồm chữ, số, '_', '.', '-' (tối đa 50 ký tự).");
        return code;
    }

    public static string Role(string? value)
    {
        var role = (value ?? "").Trim().ToUpperInvariant();
        if (!RolePattern.IsMatch(role)) throw ValidationException.For("projectRole", "Vai trò dạng UPPER_SNAKE_CASE (2–50 ký tự).");
        return role;
    }

    public static string Text(string? value, string field, int max)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0 || text.Length > max) throw ValidationException.For(field, $"Bắt buộc, tối đa {max} ký tự.");
        return text;
    }

    public static string? Optional(string? value, string field, int max)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (text.Length > max) throw ValidationException.For(field, $"Tối đa {max} ký tự.");
        return text;
    }

    public static void Positive(decimal? value, string field)
    {
        if (value is <= 0) throw ValidationException.For(field, "Phải lớn hơn 0.");
    }

    public static byte[] RowVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new RowVersionRequiredException();
        try { return Convert.FromBase64String(value); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "rowVersion không hợp lệ."); }
    }

    public static bool IsUniqueViolation(SqlException e) => e.Number is 2601 or 2627;
}

public sealed record ProjectRequest(string? ProjectCode, string? ProjectName, string? ShortName, string? ProjectType, string? ProvinceCode,
    string? WardCode, string? Address, decimal? LandAreaM2, decimal? GrossFloorAreaM2, int? PlannedUnits, long? ProjectDirectorUserId,
    DateOnly? StartDate, DateOnly? ExpectedHandoverDate, string? Description, string? RowVersion = null);
public sealed record ProjectStatusRequest(string? Status, string? Reason, string? RowVersion);
public sealed record PhaseRequest(string? PhaseCode, string? PhaseName, int? SortOrder, DateOnly? PlannedStart, DateOnly? PlannedEnd, string? Status,
    string? RowVersion = null);
public sealed record SubdivisionRequest(string? SubdivisionCode, string? SubdivisionName, string? SubdivisionType, long? ParentSubdivisionId,
    long? PhaseId, short? FloorsAbove, short? FloorsBelow, decimal? LandAreaM2, int? SortOrder, string? Status, string? RowVersion = null);
public sealed record MemberRequest(long UserId, string? ProjectRole, DateOnly? ValidFrom, DateOnly? ValidTo);
public sealed record ProjectListQuery(string? Status, string? ProjectType, string? ProvinceCode, string? Search, int Page = 1, int PageSize = 50,
    IReadOnlyList<CustomFieldFilter>? CustomFields = null);

public sealed record PhaseDto(long Id, long ProjectId, string PhaseCode, string PhaseName, int SortOrder, DateOnly? PlannedStart, DateOnly? PlannedEnd,
    string Status, string RowVersion);
public sealed record SubdivisionDto(long Id, long ProjectId, long? PhaseId, long? ParentSubdivisionId, string SubdivisionCode, string SubdivisionName,
    string SubdivisionType, short? FloorsAbove, short? FloorsBelow, decimal? LandAreaM2, int SortOrder, string SalesGateLevel,
    DateTime? SalesGateChangedAt, string Status, string RowVersion)
{
    public IReadOnlyList<SubdivisionDto>? Children { get; init; }
    /// <summary>V180: floor layout (wings / corridor) of a building, or null.</summary>
    public SubdivisionLayout? Layout { get; init; }
}
public sealed record ProjectDto(long Id, long LegalEntityId, string ProjectCode, string ProjectName, string? ShortName, string ProjectType,
    string ProvinceCode, string? WardCode, string? Address, decimal? LandAreaM2, decimal? GrossFloorAreaM2, int? PlannedUnits,
    long? ProjectDirectorUserId, DateOnly? StartDate, DateOnly? ExpectedHandoverDate, string Status, string? Description, DateTime CreatedAt,
    string RowVersion)
{
    public IReadOnlyList<PhaseDto>? Phases { get; init; }
    public IReadOnlyList<SubdivisionDto>? Subdivisions { get; init; }
    /// <summary>ADR-093: names from the administrative unit list in force; status VALID / INVALID ("mã cũ / không hợp lệ" – fixed when edited).</summary>
    public string? ProvinceName { get; init; }
    public string? WardName { get; init; }
    public string? AddressCodeStatus { get; init; }
    public string? AddressCodeProblem { get; init; }
}
public sealed record MemberDto(long Id, long ProjectId, long UserId, string ProjectRole, DateOnly ValidFrom, DateOnly? ValidTo);

/// <summary>
/// M04 projects, phases, subdivision tree, members (06 §3.5). Every query is limited by row-level security (tenant + working legal entities)
/// and by the data scope of the permission used (<see cref="IProjectAccess"/>); a project outside the scope is reported as not found.
/// The sales gate level of a subdivision is never written here (02 §4 – V105 denies it to the runtime login).
/// </summary>
public sealed class ProjectService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IUserDirectory users,
    IAuditLog audit, IEnumerable<IProjectDeletionGuard> deletionGuards, IGrantScopes grantScopes, ICustomFieldQuery customFields,
    IAdministrativeUnits adminUnits, IBusinessRules rules, IClock clock) : RepositoryBase(db)
{
    public const string EntityName = "prj.Project";
    private const string ProjectColumns = """
        Id, LegalEntityId, ProjectCode, ProjectName, ShortName, ProjectType, ProvinceCode, WardCode, Address, LandAreaM2, GrossFloorAreaM2,
        PlannedUnits, ProjectDirectorUserId, StartDate, ExpectedHandoverDate, Status, Description, CreatedAt, RowVersion
        """;
    private static readonly IReadOnlySet<string> PhaseTerminalStatuses = new HashSet<string>(StringComparer.Ordinal) { "COMPLETED", "CANCELLED" };
    private const string PhaseColumns = "Id, ProjectId, PhaseCode, PhaseName, SortOrder, PlannedStart, PlannedEnd, Status, RowVersion";
    private const string SubdivisionColumns = """
        Id, ProjectId, PhaseId, ParentSubdivisionId, SubdivisionCode, SubdivisionName, SubdivisionType, FloorsAbove, FloorsBelow, LandAreaM2,
        SortOrder, SalesGateLevel, SalesGateChangedAt, Status, RowVersion, LayoutJson
        """;

    // ------------------------------------------------------------------ projects

    public async Task<PagedResult<ProjectDto>> ListAsync(ProjectListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.View);
        var scope = await access.ForPermissionAsync(ProjectPermissions.View, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        if (scope.IsEmpty) return new PagedResult<ProjectDto>([], page, size, 0);
        var p = new
        {
            q.Status, q.ProjectType, q.ProvinceCode, Search = Like(q.Search), All = scope.All, Ids = scope.ProjectIds.DefaultIfEmpty(0).ToArray(),
            Skip = (page - 1) * size, Take = size,
            // Custom field filter (ADR-079 / ADR-084): ids from the platform service, intersected with this module's scope.
            cfIds = q.CustomFields is { Count: > 0 } cf ? await customFields.MatchingIdsJsonAsync(CustomFieldEntityTypes.Project, cf, ct) : null,
        };
        var where = $"""
            WHERE IsDeleted = 0 AND (@All = 1 OR Id IN @Ids)
              AND (@cfIds IS NULL OR {CustomFieldFilterSql.Where("Id", "@cfIds")})
              AND (@Status IS NULL OR Status = @Status) AND (@ProjectType IS NULL OR ProjectType = @ProjectType)
              AND (@ProvinceCode IS NULL OR ProvinceCode = @ProvinceCode)
              AND (@Search IS NULL OR ProjectCode LIKE @Search OR ProjectName LIKE @Search OR ShortName LIKE @Search)
            """;
        var total = await ScalarAsync<int>($"SELECT COUNT(*) FROM prj.Project {where}", p);
        var items = (await QueryAsync<ProjectRow>($"""
            SELECT {ProjectColumns} FROM prj.Project {where}
            ORDER BY ProjectCode OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY;
            """, p)).Select(r => r.ToDto()).ToList();
        return new PagedResult<ProjectDto>(await WithAddressAsync(items, ct), page, size, total);
    }

    public async Task<ProjectDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.View);
        var project = await LoadAsync(id, ProjectPermissions.View, ct);
        return (await WithAddressAsync([project.ToDto()], ct))[0] with { Phases = await PhasesAsync(id), Subdivisions = await SubdivisionRowsAsync(id) };
    }

    public async Task<ProjectDto> CreateAsync(ProjectRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.Create);
        var legalEntityId = me.LegalEntityIds.Count == 1
            ? me.LegalEntityIds[0]
            : throw new AccessDeniedException("LEGAL_ENTITY_REQUIRED", "Chọn đúng một pháp nhân chủ đầu tư (X-Legal-Entity-Id) để tạo dự án.");
        // Creating a project for a legal entity needs the create permission on the whole of that legal entity.
        var scopes = Scopes(ProjectPermissions.Create);
        if (!scopes.Any(s => s.CoversWholeLegalEntity(legalEntityId)))
            throw new ForbiddenException("Phạm vi quyền tạo dự án không bao trùm pháp nhân này.");
        var code = ProjectCatalog.Code(r.ProjectCode, "projectCode");
        var v = await ValidateAsync(r, ct);
        return await Db.InTransactionAsync(async () =>
        {
            long id;
            try
            {
                id = await ScalarAsync<long>("""
                    INSERT prj.Project (TenantId, LegalEntityId, ProjectCode, ProjectName, ShortName, ProjectType, ProvinceCode, WardCode, Address,
                        LandAreaM2, GrossFloorAreaM2, PlannedUnits, ProjectDirectorUserId, StartDate, ExpectedHandoverDate, Description, CreatedBy)
                    OUTPUT inserted.Id
                    VALUES (@TenantId, @legalEntityId, @code, @ProjectName, @ShortName, @ProjectType, @ProvinceCode, @WardCode, @Address,
                        @LandAreaM2, @GrossFloorAreaM2, @PlannedUnits, @ProjectDirectorUserId, @StartDate, @ExpectedHandoverDate, @Description, @UserId);
                    """, new
                {
                    me.TenantId, legalEntityId, code, v.ProjectName, v.ShortName, v.ProjectType, v.ProvinceCode, v.WardCode, v.Address, v.LandAreaM2,
                    v.GrossFloorAreaM2, v.PlannedUnits, v.ProjectDirectorUserId, v.StartDate, v.ExpectedHandoverDate, v.Description, me.UserId,
                });
            }
            catch (SqlException e) when (ProjectCatalog.IsUniqueViolation(e))
            {
                throw new ConflictException($"Mã dự án '{code}' đã tồn tại.", "PRJ_CODE_DUPLICATE");
            }
            await audit.WriteAsync("CREATE", EntityName, id, after: new { code, v.ProjectName, v.ProjectType, v.ProvinceCode, v.ProjectDirectorUserId },
                legalEntityId: legalEntityId, ct: ct);
            return (await WithAddressAsync([(await LoadRowAsync(id) ?? throw new NotFoundException("Dự án", id)).ToDto()], ct))[0];
        }, ct: ct);
    }

    /// <summary>Updates the profile; the code, the legal entity and the status (own command) are not changed here.</summary>
    public async Task<ProjectDto> UpdateAsync(long id, ProjectRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.Update);
        var rowVersion = ProjectCatalog.RowVersion(r.RowVersion);
        var before = await LoadAsync(id, ProjectPermissions.Update, ct);
        if (r.ProjectCode is not null && ProjectCatalog.Code(r.ProjectCode, "projectCode") != before.ProjectCode)
            throw ValidationException.For("projectCode", "Không đổi mã dự án.");
        var v = await ValidateAsync(r, ct);
        return await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE prj.Project SET ProjectName = @ProjectName, ShortName = @ShortName, ProjectType = @ProjectType, ProvinceCode = @ProvinceCode,
                    WardCode = @WardCode, Address = @Address, LandAreaM2 = @LandAreaM2, GrossFloorAreaM2 = @GrossFloorAreaM2,
                    PlannedUnits = @PlannedUnits, ProjectDirectorUserId = @ProjectDirectorUserId, StartDate = @StartDate,
                    ExpectedHandoverDate = @ExpectedHandoverDate, Description = @Description, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion;
                """, new
            {
                v.ProjectName, v.ShortName, v.ProjectType, v.ProvinceCode, v.WardCode, v.Address, v.LandAreaM2, v.GrossFloorAreaM2, v.PlannedUnits,
                v.ProjectDirectorUserId, v.StartDate, v.ExpectedHandoverDate, v.Description, me.UserId, id, rowVersion,
            });
            if (n == 0) throw new ConcurrencyConflictException();
            var after = await LoadRowAsync(id) ?? throw new NotFoundException("Dự án", id);
            await audit.WriteAsync("UPDATE", EntityName, id, before: before.ToDto(), after: after.ToDto(), legalEntityId: before.LegalEntityId, ct: ct);
            return (await WithAddressAsync([after.ToDto()], ct))[0];
        }, ct: ct);
    }

    public async Task<ProjectDto> ChangeStatusAsync(long id, ProjectStatusRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.StatusChange);
        var rowVersion = ProjectCatalog.RowVersion(r.RowVersion);
        var status = (r.Status ?? "").Trim().ToUpperInvariant();
        if (!ProjectCatalog.Statuses.Contains(status)) throw ValidationException.For("status", "Trạng thái dự án không hợp lệ.");
        var reason = ProjectCatalog.Text(r.Reason, "reason", 1000);
        var before = await LoadAsync(id, ProjectPermissions.StatusChange, ct);
        if (before.Status == status) throw new BusinessRuleException("INVALID_TRANSITION", "Dự án đã ở trạng thái này.");
        if (ProjectCatalog.TerminalStatuses.Contains(before.Status))
            throw new BusinessRuleException("INVALID_TRANSITION", "Dự án đã hoàn thành hoặc đã hủy, không đổi trạng thái.");
        // ADR-113: server-enforced status machine (standard, or the tenant's PRJ_STATUS_TRANSITIONS rule).
        var (machine, ruleVersion) = await MachineAsync(before, ct);
        if (!ProjectCatalog.TargetsFrom(machine, before.Status).Contains(status))
            throw new BusinessRuleException("PRJ_STATUS_TRANSITION_NOT_ALLOWED",
                $"Không chuyển dự án từ {before.Status} sang {status}. Được phép: {string.Join(", ", ProjectCatalog.TargetsFrom(machine, before.Status))}.");
        return await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE prj.Project SET Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion;
                """, new { status, me.UserId, id, rowVersion });
            if (n == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("STATUS_CHANGE", EntityName, id, before: new { before.Status }, after: new { Status = status, reason, transitionRuleVersion = ruleVersion },
                legalEntityId: before.LegalEntityId, ct: ct);
            return (await LoadRowAsync(id) ?? throw new NotFoundException("Dự án", id)).ToDto();
        }, ct: ct);
    }

    /// <summary>ADR-113: the statuses the project may move to now (what the status dialog offers); empty once completed / cancelled.</summary>
    public async Task<IReadOnlyList<string>> StatusTargetsAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.View);
        var project = await LoadAsync(id, ProjectPermissions.View, ct);
        var (machine, _) = await MachineAsync(project, ct);
        return ProjectCatalog.TargetsFrom(machine, project.Status);
    }

    private async Task<(IReadOnlyDictionary<string, IReadOnlySet<string>> Machine, long? RuleVersionId)> MachineAsync(ProjectRow p, CancellationToken ct)
    {
        var rule = await rules.ResolveAsync(ProjectCatalog.TransitionsRule, new RuleScope(p.LegalEntityId, p.Id), clock.BusinessToday, ct);
        return (ProjectCatalog.Transitions(rule?.ValueJson), rule?.VersionId);
    }

    public async Task DeleteAsync(long id, string? rowVersionText, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.Update);
        var rowVersion = ProjectCatalog.RowVersion(rowVersionText);
        var before = await LoadAsync(id, ProjectPermissions.Update, ct);
        await Db.InTransactionAsync(async () =>
        {
            // Lock the project first so no property can be added between the check and the delete.
            await ExecAsync("SELECT Id FROM prj.Project WITH (UPDLOCK, ROWLOCK) WHERE Id = @id;", new { id });
            foreach (var guard in deletionGuards)
                if (await guard.BlockAsync(id, ct) is { } block) throw new BusinessRuleException(block.Code, block.Message);
            var n = await ExecAsync("""
                UPDATE prj.Project SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion;
                """, new { me.UserId, id, rowVersion });
            if (n == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("DELETE", EntityName, id, before: before.ToDto(), legalEntityId: before.LegalEntityId, ct: ct);
        }, ct: ct);
    }

    // ------------------------------------------------------------------ phases

    public async Task<IReadOnlyList<PhaseDto>> ListPhasesAsync(long projectId, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.View);
        await LoadAsync(projectId, ProjectPermissions.View, ct);
        return await PhasesAsync(projectId);
    }

    public async Task<PhaseDto> SavePhaseAsync(long projectId, long? phaseId, PhaseRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.StructureManage);
        var project = await LoadAsync(projectId, ProjectPermissions.StructureManage, ct);
        var code = ProjectCatalog.Code(r.PhaseCode, "phaseCode");
        var name = ProjectCatalog.Text(r.PhaseName, "phaseName", 255);
        var status = string.IsNullOrWhiteSpace(r.Status) ? "PLANNED" : r.Status.Trim().ToUpperInvariant();
        if (!ProjectCatalog.PhaseStatuses.Contains(status)) throw ValidationException.For("status", "Trạng thái giai đoạn không hợp lệ.");
        if (r.PlannedStart is { } s && r.PlannedEnd is { } e && e < s) throw ValidationException.For("plannedEnd", "Ngày kết thúc trước ngày bắt đầu.");
        var p = new { projectId, code, name, SortOrder = r.SortOrder ?? 0, r.PlannedStart, r.PlannedEnd, status, me.TenantId, project.LegalEntityId, me.UserId };
        return await Db.InTransactionAsync(async () =>
        {
            long id;
            try
            {
                if (phaseId is null)
                {
                    id = await ScalarAsync<long>("""
                        INSERT prj.ProjectPhase (TenantId, LegalEntityId, ProjectId, PhaseCode, PhaseName, SortOrder, PlannedStart, PlannedEnd, Status, CreatedBy)
                        OUTPUT inserted.Id
                        VALUES (@TenantId, @LegalEntityId, @projectId, @code, @name, @SortOrder, @PlannedStart, @PlannedEnd, @status, @UserId);
                        """, p);
                    await audit.WriteAsync("CREATE", "prj.ProjectPhase", id, after: new { projectId, code, name, status }, legalEntityId: project.LegalEntityId, ct: ct);
                }
                else
                {
                    id = phaseId.Value;
                    var rowVersion = ProjectCatalog.RowVersion(r.RowVersion);
                    var before = await FirstAsync<PhaseRow>($"SELECT {PhaseColumns} FROM prj.ProjectPhase WHERE Id = @id AND ProjectId = @projectId AND IsDeleted = 0;",
                        new { id, projectId }) ?? throw new NotFoundException("Giai đoạn", id);
                    // A02 / ADR-113: like the project (TerminalStatuses), a completed or cancelled phase does not change status again (BQ-76 assumption).
                    if (before.Status != status && PhaseTerminalStatuses.Contains(before.Status))
                        throw new BusinessRuleException("INVALID_TRANSITION", "Giai đoạn đã hoàn thành hoặc đã hủy, không đổi trạng thái.");
                    var n = await ExecAsync("""
                        UPDATE prj.ProjectPhase SET PhaseCode = @code, PhaseName = @name, SortOrder = @SortOrder, PlannedStart = @PlannedStart,
                            PlannedEnd = @PlannedEnd, Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @id AND ProjectId = @projectId AND IsDeleted = 0 AND RowVersion = @rowVersion;
                        """, new { p.code, p.name, p.SortOrder, p.PlannedStart, p.PlannedEnd, p.status, p.UserId, id, projectId, rowVersion });
                    if (n == 0) throw new ConcurrencyConflictException();
                    await audit.WriteAsync("UPDATE", "prj.ProjectPhase", id, before: before.ToDto(), after: new { code, name, status, r.PlannedStart, r.PlannedEnd },
                        legalEntityId: project.LegalEntityId, ct: ct);
                }
            }
            catch (SqlException e) when (ProjectCatalog.IsUniqueViolation(e))
            {
                throw new ConflictException($"Mã giai đoạn '{code}' đã tồn tại trong dự án.", "PRJ_CODE_DUPLICATE");
            }
            return (await FirstAsync<PhaseRow>($"SELECT {PhaseColumns} FROM prj.ProjectPhase WHERE Id = @id;", new { id }))!.ToDto();
        }, ct: ct);
    }

    // ------------------------------------------------------------------ subdivisions

    public async Task<IReadOnlyList<SubdivisionDto>> ListSubdivisionsAsync(long projectId, bool tree, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.View);
        await LoadAsync(projectId, ProjectPermissions.View, ct);
        var flat = await SubdivisionRowsAsync(projectId);
        return tree ? BuildTree(flat) : flat;
    }

    internal static IReadOnlyList<SubdivisionDto> BuildTree(IReadOnlyList<SubdivisionDto> flat)
    {
        var byParent = flat.ToLookup(s => s.ParentSubdivisionId);
        List<SubdivisionDto> Children(long? parent, int depth) => depth > 32 ? [] :
            byParent[parent].OrderBy(s => s.SortOrder).ThenBy(s => s.SubdivisionCode, StringComparer.Ordinal)
                .Select(s => s with { Children = Children(s.Id, depth + 1) }).ToList();
        return Children(null, 0);
    }

    public async Task<SubdivisionDto> SaveSubdivisionAsync(long projectId, long? subdivisionId, SubdivisionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.StructureManage);
        var project = await LoadAsync(projectId, ProjectPermissions.StructureManage, ct);
        var code = ProjectCatalog.Code(r.SubdivisionCode, "subdivisionCode");
        var name = ProjectCatalog.Text(r.SubdivisionName, "subdivisionName", 255);
        var type = (r.SubdivisionType ?? "").Trim().ToUpperInvariant();
        if (!ProjectCatalog.SubdivisionTypes.Contains(type)) throw ValidationException.For("subdivisionType", "Loại phân khu không hợp lệ.");
        var status = string.IsNullOrWhiteSpace(r.Status) ? "ACTIVE" : r.Status.Trim().ToUpperInvariant();
        if (status is not ("ACTIVE" or "INACTIVE")) throw ValidationException.For("status", "Trạng thái phân khu không hợp lệ.");
        if (r.FloorsAbove is < 0 || r.FloorsBelow is < 0) throw ValidationException.For("floorsAbove", "Số tầng không âm.");
        ProjectCatalog.Positive(r.LandAreaM2, "landAreaM2");

        return await Db.InTransactionAsync(async () =>
        {
            // Serialise structure changes of one project so two concurrent moves cannot build a cycle.
            await ExecAsync("SELECT Id FROM prj.Project WITH (UPDLOCK, ROWLOCK) WHERE Id = @projectId;", new { projectId });
            if (r.PhaseId is { } phaseId && await ScalarAsync<int>(
                    "SELECT COUNT(*) FROM prj.ProjectPhase WHERE Id = @phaseId AND ProjectId = @projectId AND IsDeleted = 0;", new { phaseId, projectId }) == 0)
                throw ValidationException.For("phaseId", "Giai đoạn không thuộc dự án.");
            if (r.ParentSubdivisionId is { } parentId)
            {
                var parents = (await QueryAsync<(long Id, long? ParentSubdivisionId)>(
                    "SELECT Id, ParentSubdivisionId FROM prj.Subdivision WHERE ProjectId = @projectId AND IsDeleted = 0;", new { projectId }))
                    .ToDictionary(x => x.Id, x => x.ParentSubdivisionId);
                if (!parents.ContainsKey(parentId)) throw ValidationException.For("parentSubdivisionId", "Phân khu cha không thuộc dự án.");
                if (subdivisionId is { } self && CreatesCycle(parents, self, parentId))
                    throw new BusinessRuleException("PRJ_SUBDIVISION_CYCLE", "Phân khu không thể nằm dưới chính nó hoặc phân khu con của nó.");
            }
            var p = new
            {
                me.TenantId, project.LegalEntityId, projectId, r.PhaseId, r.ParentSubdivisionId, code, name, type, r.FloorsAbove, r.FloorsBelow,
                r.LandAreaM2, SortOrder = r.SortOrder ?? 0, status, me.UserId,
            };
            long id;
            try
            {
                if (subdivisionId is null)
                {
                    id = await ScalarAsync<long>("""
                        INSERT prj.Subdivision (TenantId, LegalEntityId, ProjectId, PhaseId, ParentSubdivisionId, SubdivisionCode, SubdivisionName,
                            SubdivisionType, FloorsAbove, FloorsBelow, LandAreaM2, SortOrder, Status, CreatedBy)
                        OUTPUT inserted.Id
                        VALUES (@TenantId, @LegalEntityId, @projectId, @PhaseId, @ParentSubdivisionId, @code, @name, @type, @FloorsAbove, @FloorsBelow,
                            @LandAreaM2, @SortOrder, @status, @UserId);
                        """, p);
                    await audit.WriteAsync("CREATE", "prj.Subdivision", id, after: new { projectId, code, name, type, r.ParentSubdivisionId },
                        legalEntityId: project.LegalEntityId, ct: ct);
                }
                else
                {
                    id = subdivisionId.Value;
                    var rowVersion = ProjectCatalog.RowVersion(r.RowVersion);
                    var before = await FirstAsync<SubdivisionRow>(
                        $"SELECT {SubdivisionColumns} FROM prj.Subdivision WHERE Id = @id AND ProjectId = @projectId AND IsDeleted = 0;",
                        new { id, projectId }) ?? throw new NotFoundException("Phân khu", id);
                    var n = await ExecAsync("""
                        UPDATE prj.Subdivision SET PhaseId = @PhaseId, ParentSubdivisionId = @ParentSubdivisionId, SubdivisionCode = @code,
                            SubdivisionName = @name, SubdivisionType = @type, FloorsAbove = @FloorsAbove, FloorsBelow = @FloorsBelow,
                            LandAreaM2 = @LandAreaM2, SortOrder = @SortOrder, Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @id AND ProjectId = @projectId AND IsDeleted = 0 AND RowVersion = @rowVersion;
                        """, new
                    {
                        p.PhaseId, p.ParentSubdivisionId, code, name, type, p.FloorsAbove, p.FloorsBelow, p.LandAreaM2, p.SortOrder, status, p.UserId,
                        id, projectId, rowVersion,
                    });
                    if (n == 0) throw new ConcurrencyConflictException();
                    await audit.WriteAsync("UPDATE", "prj.Subdivision", id, before: before.ToDto(),
                        after: new { code, name, type, r.ParentSubdivisionId, r.PhaseId, status }, legalEntityId: project.LegalEntityId, ct: ct);
                }
            }
            catch (SqlException e) when (ProjectCatalog.IsUniqueViolation(e))
            {
                throw new ConflictException($"Mã phân khu '{code}' đã tồn tại trong dự án.", "PRJ_CODE_DUPLICATE");
            }
            return (await FirstAsync<SubdivisionRow>($"SELECT {SubdivisionColumns} FROM prj.Subdivision WHERE Id = @id;", new { id }))!.ToDto();
        }, ct: ct);
    }

    /// <summary>
    /// V180: sets (or, with <c>Layout</c> null, clears) the floor layout of a subdivision – wings on each side of a corridor, shown by the
    /// inventory grid. Display configuration only; same permission as the rest of the structure (prj.structure.manage), optimistic concurrency
    /// on the subdivision's RowVersion, audited as LAYOUT with the layout before and after.
    /// </summary>
    public async Task<SubdivisionDto> SaveLayoutAsync(long projectId, long subdivisionId, SubdivisionLayoutRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.StructureManage);
        var project = await LoadAsync(projectId, ProjectPermissions.StructureManage, ct);
        var layout = r.Layout is null ? null : SubdivisionLayouts.Normalize(r.Layout);
        var json = layout is null ? null : SubdivisionLayouts.Serialize(layout);
        var rowVersion = ProjectCatalog.RowVersion(r.RowVersion);
        return await Db.InTransactionAsync(async () =>
        {
            var before = await FirstAsync<SubdivisionRow>(
                $"SELECT {SubdivisionColumns} FROM prj.Subdivision WHERE Id = @subdivisionId AND ProjectId = @projectId AND IsDeleted = 0;",
                new { subdivisionId, projectId }) ?? throw new NotFoundException("Phân khu", subdivisionId);
            var n = await ExecAsync("""
                UPDATE prj.Subdivision SET LayoutJson = @json, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @subdivisionId AND ProjectId = @projectId AND IsDeleted = 0 AND RowVersion = @rowVersion;
                """, new { json, me.UserId, subdivisionId, projectId, rowVersion });
            if (n == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("LAYOUT", "prj.Subdivision", subdivisionId, before: new { layout = before.ToDto().Layout },
                after: new { layout }, legalEntityId: project.LegalEntityId, ct: ct);
            return (await FirstAsync<SubdivisionRow>($"SELECT {SubdivisionColumns} FROM prj.Subdivision WHERE Id = @subdivisionId;",
                new { subdivisionId }))!.ToDto();
        }, ct: ct);
    }

    /// <summary>Whether putting <paramref name="self"/> under <paramref name="newParent"/> makes it its own ancestor.</summary>
    internal static bool CreatesCycle(IReadOnlyDictionary<long, long?> parentOf, long self, long newParent)
    {
        var seen = new HashSet<long>();
        for (long? at = newParent; at is { } x; at = parentOf.GetValueOrDefault(x))
        {
            if (x == self || !seen.Add(x)) return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ members

    public async Task<IReadOnlyList<MemberDto>> ListMembersAsync(long projectId, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.MemberManage);
        await LoadAsync(projectId, ProjectPermissions.MemberManage, ct);
        return (await QueryAsync<MemberDto>("""
            SELECT Id, ProjectId, UserId, ProjectRole, ValidFrom, ValidTo FROM prj.ProjectMember WHERE ProjectId = @projectId
            ORDER BY ValidFrom DESC, Id DESC;
            """, new { projectId })).ToList();
    }

    public async Task<MemberDto> AddMemberAsync(long projectId, MemberRequest r, DateOnly today, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.MemberManage);
        var project = await LoadAsync(projectId, ProjectPermissions.MemberManage, ct);
        var role = ProjectCatalog.Role(r.ProjectRole);
        var from = r.ValidFrom ?? today;
        if (r.ValidTo is { } to && to < from) throw ValidationException.For("validTo", "Ngày hết hiệu lực trước ngày bắt đầu.");
        var user = (await users.GetUsersAsync([r.UserId], ct)).SingleOrDefault();
        if (user is not { IsActive: true, UserType: "INTERNAL" }) throw ValidationException.For("userId", "Người dùng nội bộ không tồn tại hoặc không hoạt động.");
        return await Db.InTransactionAsync(async () =>
        {
            long id;
            try
            {
                id = await ScalarAsync<long>("""
                    INSERT prj.ProjectMember (TenantId, ProjectId, UserId, ProjectRole, ValidFrom, ValidTo, CreatedBy)
                    OUTPUT inserted.Id VALUES (@TenantId, @projectId, @UserId, @role, @from, @ValidTo, @Actor);
                    """, new { me.TenantId, projectId, r.UserId, role, from, r.ValidTo, Actor = me.UserId });
            }
            catch (SqlException e) when (ProjectCatalog.IsUniqueViolation(e))
            {
                throw new ConflictException("Người dùng đã có vai trò này trong dự án từ ngày đó.");
            }
            await audit.WriteAsync("ADD_MEMBER", EntityName, projectId, after: new { memberId = id, r.UserId, role, from, r.ValidTo },
                legalEntityId: project.LegalEntityId, ct: ct);
            return new MemberDto(id, projectId, r.UserId, role, from, r.ValidTo);
        }, ct: ct);
    }

    /// <summary>Ends a membership: kept as history (ValidTo = yesterday) once it has started, removed when it has not started yet.</summary>
    public async Task EndMemberAsync(long projectId, long memberId, DateOnly today, CancellationToken ct = default)
    {
        permissions.Ensure(ProjectPermissions.MemberManage);
        var project = await LoadAsync(projectId, ProjectPermissions.MemberManage, ct);
        await Db.InTransactionAsync(async () =>
        {
            var m = await FirstAsync<MemberDto>("""
                SELECT Id, ProjectId, UserId, ProjectRole, ValidFrom, ValidTo FROM prj.ProjectMember WITH (UPDLOCK)
                WHERE Id = @memberId AND ProjectId = @projectId;
                """, new { memberId, projectId }) ?? throw new NotFoundException("Thành viên dự án", memberId);
            var yesterday = today.AddDays(-1);
            if (m.ValidTo is { } end && end < today) throw new BusinessRuleException("INVALID_TRANSITION", "Thành viên đã hết hiệu lực.");
            if (m.ValidFrom >= today)
                await ExecAsync("DELETE prj.ProjectMember WHERE Id = @memberId;", new { memberId });
            else
                await ExecAsync("UPDATE prj.ProjectMember SET ValidTo = @yesterday, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @memberId;",
                    new { yesterday, me.UserId, memberId });
            await audit.WriteAsync("END_MEMBER", EntityName, projectId, before: m, legalEntityId: project.LegalEntityId, ct: ct);
        }, ct: ct);
    }

    // ------------------------------------------------------------------ helpers

    private sealed record Validated(string ProjectName, string? ShortName, string ProjectType, string ProvinceCode, string? WardCode, string? Address,
        decimal? LandAreaM2, decimal? GrossFloorAreaM2, int? PlannedUnits, long? ProjectDirectorUserId, DateOnly? StartDate,
        DateOnly? ExpectedHandoverDate, string? Description);

    /// <summary>
    /// ADR-093: the province and commune codes must be in force in the administrative unit list and the commune inside the province – on create
    /// and on every profile edit (an old record with a superseded / unknown code is shown as "mã cũ" and must be fixed when edited).
    /// </summary>
    private async Task<Validated> ValidateAsync(ProjectRequest r, CancellationToken ct)
    {
        var type = (r.ProjectType ?? "").Trim().ToUpperInvariant();
        if (!ProjectCatalog.Types.Contains(type)) throw ValidationException.For("projectType", "Loại dự án không hợp lệ.");
        ProjectCatalog.Positive(r.LandAreaM2, "landAreaM2");
        ProjectCatalog.Positive(r.GrossFloorAreaM2, "grossFloorAreaM2");
        if (r.PlannedUnits is < 0) throw ValidationException.For("plannedUnits", "Không âm.");
        if (r.StartDate is { } s && r.ExpectedHandoverDate is { } h && h < s)
            throw ValidationException.For("expectedHandoverDate", "Ngày bàn giao dự kiến trước ngày khởi công.");
        if (r.ProjectDirectorUserId is { } director)
        {
            var u = (await users.GetUsersAsync([director])).SingleOrDefault();
            if (u is not { IsActive: true, UserType: "INTERNAL" })
                throw ValidationException.For("projectDirectorUserId", "Giám đốc dự án phải là người dùng nội bộ đang hoạt động.");
        }
        var (province, ward) = await adminUnits.RequireAsync(ProjectCatalog.Optional(r.ProvinceCode, "provinceCode", 10),
            ProjectCatalog.Optional(r.WardCode, "wardCode", 10), provinceRequired: true, "provinceCode", "wardCode", ct: ct);
        return new Validated(ProjectCatalog.Text(r.ProjectName, "projectName", 255), ProjectCatalog.Optional(r.ShortName, "shortName", 100), type,
            province!.Code, ward?.Code,
            ProjectCatalog.Optional(r.Address, "address", 500), r.LandAreaM2, r.GrossFloorAreaM2, r.PlannedUnits, r.ProjectDirectorUserId, r.StartDate,
            r.ExpectedHandoverDate, ProjectCatalog.Optional(r.Description, "description", 4000));
    }

    /// <summary>Names and validity of the stored address codes (old codes are shown, never rewritten on read).</summary>
    private async Task<IReadOnlyList<ProjectDto>> WithAddressAsync(IReadOnlyList<ProjectDto> items, CancellationToken ct)
    {
        var checks = await adminUnits.CheckAsync(items.Select(p => ((string?)p.ProvinceCode, p.WardCode)).ToList(), ct: ct);
        return items.Select((p, i) => p with
        {
            ProvinceName = checks[i].Province?.FullName, WardName = checks[i].Commune?.FullName, AddressCodeStatus = checks[i].Status,
            AddressCodeProblem = checks[i].Problem,
        }).ToList();
    }

    private List<ScopeDocument> Scopes(string permission)
    {
        var list = new List<ScopeDocument>();
        foreach (var json in grantScopes.ScopesFor(permission))
        {
            try { list.Add(ScopeDocument.Parse(json)); }
            catch (ValidationException) { }
        }
        return list;
    }

    /// <summary>A project visible through RLS and inside the permission's scope; otherwise 404 (never reveal it exists, 06 §1.8).</summary>
    private async Task<ProjectRow> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var scope = await access.ForPermissionAsync(permission, ct);
        if (!scope.Allows(id)) throw new NotFoundException("Dự án", id);
        return await LoadRowAsync(id) ?? throw new NotFoundException("Dự án", id);
    }

    private Task<ProjectRow?> LoadRowAsync(long id) =>
        FirstAsync<ProjectRow>($"SELECT {ProjectColumns} FROM prj.Project WHERE Id = @id AND IsDeleted = 0;", new { id });

    private async Task<IReadOnlyList<PhaseDto>> PhasesAsync(long projectId) =>
        (await QueryAsync<PhaseRow>($"SELECT {PhaseColumns} FROM prj.ProjectPhase WHERE ProjectId = @projectId AND IsDeleted = 0 ORDER BY SortOrder, PhaseCode;",
            new { projectId })).Select(p => p.ToDto()).ToList();

    private async Task<IReadOnlyList<SubdivisionDto>> SubdivisionRowsAsync(long projectId) =>
        (await QueryAsync<SubdivisionRow>($"""
            SELECT {SubdivisionColumns} FROM prj.Subdivision WHERE ProjectId = @projectId AND IsDeleted = 0 ORDER BY SortOrder, SubdivisionCode;
            """, new { projectId })).Select(s => s.ToDto()).ToList();

    internal sealed record ProjectRow(long Id, long LegalEntityId, string ProjectCode, string ProjectName, string? ShortName, string ProjectType,
        string ProvinceCode, string? WardCode, string? Address, decimal? LandAreaM2, decimal? GrossFloorAreaM2, int? PlannedUnits,
        long? ProjectDirectorUserId, DateOnly? StartDate, DateOnly? ExpectedHandoverDate, string Status, string? Description, DateTime CreatedAt,
        byte[] RowVersion)
    {
        public ProjectDto ToDto() => new(Id, LegalEntityId, ProjectCode, ProjectName, ShortName, ProjectType, ProvinceCode, WardCode, Address,
            LandAreaM2, GrossFloorAreaM2, PlannedUnits, ProjectDirectorUserId, StartDate, ExpectedHandoverDate, Status, Description, CreatedAt,
            Convert.ToBase64String(RowVersion));
    }

    private sealed record PhaseRow(long Id, long ProjectId, string PhaseCode, string PhaseName, int SortOrder, DateOnly? PlannedStart,
        DateOnly? PlannedEnd, string Status, byte[] RowVersion)
    {
        public PhaseDto ToDto() => new(Id, ProjectId, PhaseCode, PhaseName, SortOrder, PlannedStart, PlannedEnd, Status, Convert.ToBase64String(RowVersion));
    }

    private sealed record SubdivisionRow(long Id, long ProjectId, long? PhaseId, long? ParentSubdivisionId, string SubdivisionCode,
        string SubdivisionName, string SubdivisionType, short? FloorsAbove, short? FloorsBelow, decimal? LandAreaM2, int SortOrder,
        string SalesGateLevel, DateTime? SalesGateChangedAt, string Status, byte[] RowVersion, string? LayoutJson)
    {
        public SubdivisionDto ToDto() => new(Id, ProjectId, PhaseId, ParentSubdivisionId, SubdivisionCode, SubdivisionName, SubdivisionType,
            FloorsAbove, FloorsBelow, LandAreaM2, SortOrder, SalesGateLevel, SalesGateChangedAt, Status, Convert.ToBase64String(RowVersion))
        { Layout = SubdivisionLayouts.Parse(LayoutJson) };
    }
}
