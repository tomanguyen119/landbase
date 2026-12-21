using LandBase.Modules.Construction.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Construction;

public sealed record MilestoneStatusMapInput(long? ProjectId, string? MilestoneCode, string? ConstructionStatus, string? ScopeType, long? SubdivisionId,
    int? FloorFrom, int? FloorTo, IReadOnlyList<long>? PropertyIds, string? Note);
public sealed record MilestoneStatusMapUpdate(string? ConstructionStatus, bool? IsActive, string? Note, string? RowVersion);

public sealed record MilestoneStatusMapDto(long Id, long LegalEntityId, long ProjectId, string MilestoneCode, string ConstructionStatus, string ScopeType,
    long? SubdivisionId, short? FloorFrom, short? FloorTo, bool IsActive, string? Note, long? CreatedBy, DateTime CreatedAt, string RowVersion)
{
    public IReadOnlyList<long> PropertyIds { get; init; } = [];
}

/// <summary>
/// LD-026: the configurable mapping "milestone code → CONSTRUCTION status of the units" with a scope – the whole project, a block / subdivision
/// (its child subdivisions included), a floor range (FloorNo as a whole number, optionally inside one block) or a list of units. The scope of a
/// mapping never changes once written: deactivate it and add another (V179). Permissions: ops.milestone.view / ops.milestone.manage.
/// </summary>
public sealed class MilestoneStatusMapService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access,
    IProjectDirectory projects, IPropertySalesDirectory units, IAuditLog audit) : RepositoryBase(db)
{
    public const string Entity = "ops.MilestoneStatusMap";
    public static readonly IReadOnlyList<string> Targets = ConstructionProgress.Steps.Skip(1).ToArray();
    public static readonly IReadOnlyList<string> ScopeTypes = ["PROJECT", "SUBDIVISION", "FLOOR_RANGE", "UNITS"];

    private const string Select = """
        SELECT m.Id, m.LegalEntityId, m.ProjectId, m.MilestoneCode, m.ConstructionStatus, m.ScopeType, m.SubdivisionId, m.FloorFrom, m.FloorTo, m.IsActive,
               m.Note, m.CreatedBy, m.CreatedAt, CONVERT(varchar(20), CAST(m.RowVersion AS bigint)) AS RowVersion
        FROM ops.MilestoneStatusMap m
        """;

    public async Task<IReadOnlyList<MilestoneStatusMapDto>> ListAsync(long projectId, CancellationToken ct = default)
    {
        permissions.Ensure(ConstructionPermissions.MilestoneView);
        if (await projects.GetProjectAsync(projectId, ct) is null || !(await access.ForPermissionAsync(ConstructionPermissions.MilestoneView, ct)).Allows(projectId))
            throw new NotFoundException("Dự án", projectId);
        var maps = (await QueryAsync<MilestoneStatusMapDto>(Select + " WHERE m.ProjectId = @projectId AND m.IsDeleted = 0 ORDER BY m.MilestoneCode, m.Id;",
            new { projectId })).ToList();
        if (maps.Count == 0) return maps;
        var listed = (await QueryAsync<(long MapId, long PropertyId)>("SELECT MapId, PropertyId FROM ops.MilestoneStatusMapUnit WHERE MapId IN @ids;",
            new { ids = maps.Select(x => x.Id).ToArray() })).ToLookup(x => x.MapId, x => x.PropertyId);
        return maps.Select(x => x with { PropertyIds = listed[x.Id].Order().ToList() }).ToList();
    }

    public async Task<MilestoneStatusMapDto> CreateAsync(MilestoneStatusMapInput r, CancellationToken ct = default)
    {
        permissions.Ensure(ConstructionPermissions.MilestoneManage);
        var projectId = Input.Required(r.ProjectId, "projectId");
        var project = await projects.GetProjectAsync(projectId, ct);
        if (project is null || !(await access.ForPermissionAsync(ConstructionPermissions.MilestoneManage, ct)).Allows(projectId))
            throw new NotFoundException("Dự án", projectId);
        var code = Input.Code(r.MilestoneCode, "milestoneCode");
        var target = Input.OneOf(r.ConstructionStatus, "constructionStatus", Targets.ToArray());
        var scope = Input.OneOf(r.ScopeType, "scopeType", ScopeTypes.ToArray());
        var note = Input.Optional(r.Note, "note", 1000);
        long? sub = null;
        short? from = null, to = null;
        long[] ids = [];
        if (scope is "SUBDIVISION" or "FLOOR_RANGE" && r.SubdivisionId is { } sid)
        {
            if ((await projects.GetSubdivisionAsync(sid, ct))?.ProjectId != projectId) throw ValidationException.For("subdivisionId", "Phân khu không thuộc dự án.");
            sub = sid;
        }
        if (scope == "SUBDIVISION" && sub is null) throw ValidationException.For("subdivisionId", "Chọn block / phân khu.");
        if (scope == "FLOOR_RANGE")
        {
            if (r.FloorFrom is not { } f || r.FloorTo is not { } t || f < -10 || t > 300 || t < f)
                throw ValidationException.For("floorFrom", "Khoảng tầng: từ tầng ≤ đến tầng (số nguyên).");
            (from, to) = ((short)f, (short)t);
        }
        if (scope == "UNITS")
        {
            ids = (r.PropertyIds ?? []).Distinct().ToArray();
            if (ids.Length is 0 or > 2000) throw ValidationException.For("propertyIds", "Chọn 1–2000 căn.");
            foreach (var id in ids)
                if ((await units.GetAsync(id, ct))?.ProjectId != projectId) throw ValidationException.For("propertyIds", $"Căn {id} không thuộc dự án.");
        }
        var newId = await Db.InTransactionAsync(async () =>
        {
            var mapId = await ScalarAsync<long>("""
                INSERT INTO ops.MilestoneStatusMap (TenantId, LegalEntityId, ProjectId, MilestoneCode, ConstructionStatus, ScopeType, SubdivisionId, FloorFrom, FloorTo,
                    Note, CreatedBy)
                VALUES (@TenantId, @LegalEntityId, @projectId, @code, @target, @scope, @sub, @from, @to, @note, @UserId);
                SELECT CAST(SCOPE_IDENTITY() AS bigint);
                """, new { me.TenantId, project.LegalEntityId, projectId, code, target, scope, sub, from, to, note, me.UserId });
            foreach (var pid in ids)
                await ExecAsync("""
                    INSERT INTO ops.MilestoneStatusMapUnit (TenantId, MapId, PropertyId, CreatedBy) VALUES (@TenantId, @mapId, @pid, @UserId);
                    """, new { me.TenantId, mapId, pid, me.UserId });
            await audit.WriteAsync("CREATE", Entity, mapId, after: new { projectId, code, target, scope, sub, from, to, units = ids.Length },
                legalEntityId: project.LegalEntityId, ct: ct);
            return mapId;
        }, ct: ct);
        return await GetAsync(newId, ConstructionPermissions.MilestoneManage, ct);
    }

    /// <summary>Target status, active flag and note only; the scope is fixed (V179).</summary>
    public async Task<MilestoneStatusMapDto> UpdateAsync(long id, MilestoneStatusMapUpdate r, CancellationToken ct = default)
    {
        var rv = MilestoneService.RowVersion(r.RowVersion);
        var before = await GetAsync(id, ConstructionPermissions.MilestoneManage, ct);
        var target = r.ConstructionStatus is null ? before.ConstructionStatus : Input.OneOf(r.ConstructionStatus, "constructionStatus", Targets.ToArray());
        var active = r.IsActive ?? before.IsActive;
        var note = Input.Optional(r.Note, "note", 1000);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ops.MilestoneStatusMap SET ConstructionStatus = @target, IsActive = @active, Note = @note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND IsDeleted = 0 AND CAST(RowVersion AS bigint) = @rv;
                    """, new { target, active, note, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("UPDATE", Entity, id, before: new { before.ConstructionStatus, before.IsActive, before.Note },
                after: new { ConstructionStatus = target, IsActive = active, Note = note }, legalEntityId: before.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ConstructionPermissions.MilestoneManage, ct);
    }

    private async Task<MilestoneStatusMapDto> GetAsync(long id, string permission, CancellationToken ct)
    {
        permissions.Ensure(permission);
        var m = await FirstAsync<MilestoneStatusMapDto>(Select + " WHERE m.Id = @id AND m.IsDeleted = 0;", new { id });
        if (m is null || !(await access.ForPermissionAsync(permission, ct)).Allows(m.ProjectId)) throw new NotFoundException("Ánh xạ mốc", id);
        var ids = (await QueryAsync<long>("SELECT PropertyId FROM ops.MilestoneStatusMapUnit WHERE MapId = @id ORDER BY PropertyId;", new { id })).ToList();
        return m with { PropertyIds = ids };
    }
}

/// <summary>
/// LD-026: applied when a milestone is confirmed, in the confirmation's transaction. Every active mapping of the project for the milestone code
/// names a target CONSTRUCTION status and a scope; when the milestone belongs to a subdivision only units of that subdivision (and its children) are
/// touched. Each unit moves forward stage by stage up to the highest target that covers it, through <see cref="IPropertyStatusService"/>
/// (source ops / ops.Milestone / the milestone id: the status history names the milestone). Stages disabled for the unit's category are jumped
/// over; a unit already at or beyond the target – or outside progress (HANDOVER_READY …) – is left alone: a milestone never moves a status back.
/// </summary>
public sealed class MilestoneUnitStatusApplier(IDbSession db, IProjectDirectory projects, IPropertyConstructionScope scope, IPropertyStatusService statuses)
    : RepositoryBase(db)
{
    private sealed record MapRow(long Id, string ConstructionStatus, string ScopeType, long? SubdivisionId, short? FloorFrom, short? FloorTo);

    public async Task<int> ApplyAsync(long milestoneId, long projectId, long? subdivisionId, string code, CancellationToken ct)
    {
        var maps = (await QueryAsync<MapRow>("""
            SELECT Id, ConstructionStatus, ScopeType, SubdivisionId, FloorFrom, FloorTo FROM ops.MilestoneStatusMap
            WHERE ProjectId = @projectId AND MilestoneCode = @code AND IsActive = 1 AND IsDeleted = 0 ORDER BY Id;
            """, new { projectId, code })).ToList();
        if (maps.Count == 0) return 0;
        var tree = (await projects.ListSubdivisionsAsync(projectId, ct)).ToLookup(s => s.ParentSubdivisionId ?? 0, s => s.Id);
        HashSet<long> Below(long root)
        {
            var set = new HashSet<long> { root };
            var queue = new Queue<long>([root]);
            while (queue.Count > 0)
                foreach (var child in tree[queue.Dequeue()])
                    if (set.Add(child)) queue.Enqueue(child);
            return set;
        }
        var milestoneScope = subdivisionId is { } ms ? Below(ms) : null;

        var targets = new Dictionary<long, (ConstructionUnit Unit, int Target)>();
        foreach (var map in maps)
        {
            HashSet<long>? subs = map.SubdivisionId is { } s ? Below(s) : null;
            if (milestoneScope is not null) subs = subs is null ? milestoneScope : subs.Intersect(milestoneScope).ToHashSet();
            IReadOnlyCollection<long>? ids = null;
            if (map.ScopeType == "UNITS")
                ids = (await QueryAsync<long>("SELECT PropertyId FROM ops.MilestoneStatusMapUnit WHERE MapId = @Id;", new { map.Id })).ToList();
            var found = await scope.UnitsAsync(projectId, subs, map.FloorFrom, map.FloorTo, ids, ct);
            var target = ConstructionProgress.IndexOf(map.ConstructionStatus);
            foreach (var u in found)
                if (!targets.TryGetValue(u.Id, out var t) || t.Target < target) targets[u.Id] = (u, target);
        }

        var moved = 0;
        foreach (var (unit, target) in targets.Values.OrderBy(x => x.Unit.PropertyCode, StringComparer.Ordinal))
        {
            var current = ConstructionProgress.IndexOf(unit.ConstructionStatus);
            if (current < 0 || current >= target) continue;
            var changed = false;
            for (var k = current + 1; k <= target; k++)
            {
                var cmd = new StatusChangeCommand(unit.Id, StatusDimensions.Construction, ConstructionProgress.Steps[k], "ops", TriggerKinds.Event,
                    SourceType: MilestoneService.Entity, SourceId: milestoneId, Reason: $"Mốc thi công {code} đã xác nhận");
                var preview = await statuses.PreviewAsync(cmd, ct);
                if (!preview.Allowed)
                {
                    if (preview.ErrorCode == "PROP_STATUS_DISABLED") continue;   // stage not used for this category: jumped over
                    throw new BusinessRuleException("OPS_UNIT_STATUS_BLOCKED",
                        $"Căn {unit.PropertyCode} không chuyển được trạng thái thi công sang {ConstructionProgress.Steps[k]}: {preview.Message}");
                }
                await statuses.ChangeAsync(cmd, ct);
                changed = true;
            }
            if (changed) moved++;
        }
        return moved;
    }
}
