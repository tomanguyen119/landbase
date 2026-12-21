using LandBase.Platform.Abstractions;

namespace LandBase.Modules.Project.Contracts;

/// <summary>Permissions of M04 (05 §7, prj.*). Milestones (prj.milestone.*) come with the construction/collection slice.</summary>
public static class ProjectPermissions
{
    public const string View = "prj.project.view";
    public const string Create = "prj.project.create";
    public const string Update = "prj.project.update";
    public const string StatusChange = "prj.project.status.change";
    /// <summary>Phases and the subdivision tree – never the sales gate level (02 §4). 06 §3.5 calls it prj.subdivision.manage.</summary>
    public const string StructureManage = "prj.structure.manage";
    public const string MemberManage = "prj.member.manage";
    /// <summary>ADR-113: lifecycle stages and gate checklist of a project (start / complete / skip / reopen, checks done / not applicable).</summary>
    public const string LifecycleManage = "prj.lifecycle.manage";
    /// <summary>LD-041: approve closing a lifecycle stage whose template requires a second approval (workflow PROJECT_STAGE_CLOSE) – a person other
    /// than the requester, never AI.</summary>
    public const string LifecycleApprove = "prj.lifecycle.approve";
}

/// <summary>
/// Projects the current actor may act on through one permission (data scope L5, 05 §3), on top of row-level security (tenant + working
/// legal entities). <see cref="All"/>: every project the legal-entity context shows.
/// </summary>
public sealed record ProjectAccess(bool All, IReadOnlySet<long> ProjectIds)
{
    public static readonly ProjectAccess None = new(false, new HashSet<long>());
    public bool Allows(long projectId) => All || ProjectIds.Contains(projectId);
    public bool IsEmpty => !All && ProjectIds.Count == 0;
}

public interface IProjectAccess
{
    Task<ProjectAccess> ForPermissionAsync(string permissionCode, CancellationToken ct = default);
}

public sealed record ProjectInfo(long Id, long LegalEntityId, string ProjectCode, string ProjectName, string ProjectType, string Status);

/// <summary>Subdivision facts other modules need, e.g. the sales gate checked before a property is released (10 §5.1 GUARD_SALES_GATE).</summary>
public sealed record SubdivisionInfo(long Id, long ProjectId, long LegalEntityId, string SubdivisionCode, string SubdivisionName,
    string SalesGateLevel, string Status, long? ParentSubdivisionId);

/// <summary>Read-only lookups of M04 for other modules (row-level security applies; absent = not visible).</summary>
public interface IProjectDirectory
{
    Task<ProjectInfo?> GetProjectAsync(long projectId, CancellationToken ct = default);
    Task<SubdivisionInfo?> GetSubdivisionAsync(long subdivisionId, CancellationToken ct = default);
    Task<IReadOnlyList<SubdivisionInfo>> ListSubdivisionsAsync(long projectId, CancellationToken ct = default);
    /// <summary>The project of a (not deleted, visible) phase, or null.</summary>
    Task<long?> GetPhaseProjectIdAsync(long phaseId, CancellationToken ct = default);
    /// <summary>The code of a (not deleted, visible) phase – the sales wave fact of promotions (ADR-083) – or null.</summary>
    Task<string?> GetPhaseCodeAsync(long phaseId, CancellationToken ct = default);
    /// <summary>A (not deleted, visible) project of the legal entity by its code – imports that name projects by code (ADR-102) – or null.</summary>
    Task<ProjectInfo?> FindProjectByCodeAsync(long legalEntityId, string projectCode, CancellationToken ct = default);
    /// <summary>Ids of the (not deleted, visible) projects of the legal entities – whether a project scope covers whole legal entities (ADR-102).</summary>
    Task<IReadOnlyList<long>> ListProjectIdsAsync(IReadOnlyCollection<long> legalEntityIds, CancellationToken ct = default);
    /// <summary>V180: the floor layouts (wings / corridor) of the project's subdivisions that have one, by subdivision id.</summary>
    Task<IReadOnlyDictionary<long, SubdivisionLayout>> ListSubdivisionLayoutsAsync(long projectId, CancellationToken ct = default);
}

/// <summary>
/// V180: how the units of one floor of a building are arranged – wings on each side of a corridor. Display configuration only (inventory grid):
/// it changes no status, price or sales rule. A unit belongs to the wing whose [FromUnit, ToUnit] range contains its unit number (numeric
/// comparison when both sides are numbers, else ordinal); units in no wing are shown in a group "Khác".
/// </summary>
public sealed record SubdivisionLayout(int V, string CorridorLabel, IReadOnlyList<SubdivisionLayoutWing> Wings);
public sealed record SubdivisionLayoutWing(string Code, string Name, string FromUnit, string ToUnit, string? Note);

/// <summary>Sales gate levels in order (02 §4).</summary>
public static class SalesGate
{
    public static readonly IReadOnlyList<string> Levels = ["CLOSED", "HOLD", "DEPOSIT", "CONTRACT"];
    public static bool AtLeast(string level, string required) => Rank(level) >= Rank(required);
    private static int Rank(string level)
    {
        for (var i = 0; i < Levels.Count; i++) if (Levels[i] == level) return i;
        return -1;
    }
}

/// <summary>
/// Implemented by modules that hold records of a project (e.g. M06 properties): a project is soft-deleted only when no guard objects
/// (06 §3.5 PRJ_HAS_PROPERTIES). Lets M04 stay ignorant of the modules downstream of it.
/// </summary>
public interface IProjectDeletionGuard
{
    /// <summary>Error code and message when the project must not be deleted; null otherwise.</summary>
    Task<(string Code, string Message)?> BlockAsync(long projectId, CancellationToken ct = default);
}

/// <summary>
/// The only way to change a subdivision's sales gate (02 §4): called by M05 when a sales-gate decision is APPROVED, inside the approval's
/// transaction. Writes through prj.usp_SetSalesGateLevel (the runtime login cannot update the column directly, V105) and publishes
/// <see cref="SubdivisionSalesGateChanged"/>. An architecture test allows only the Legal module to use it.
/// </summary>
public interface ISubdivisionSalesGateWriter
{
    /// <summary>Moves the gate from <paramref name="fromLevel"/> to <paramref name="toLevel"/>; throws LGL_GATE_SNAPSHOT_STALE (409) when the
    /// gate is no longer at <paramref name="fromLevel"/>.</summary>
    Task SetAsync(long subdivisionId, string fromLevel, string toLevel, long decisionId, long approvedBy, CancellationToken ct = default);
}

/// <summary>Outbox event of an approved sales-gate change (03 §2.1 step 10). No PII.</summary>
public sealed record SubdivisionSalesGateChanged(long TenantId, long? LegalEntityId, long ProjectId, long SubdivisionId, string FromLevel,
    string ToLevel, long DecisionId, long ApprovedBy, DateTime ChangedAt) : IIntegrationEvent
{
    public string EventType => "Subdivision.SalesGateChanged";
    public int EventVersion => 1;
}
