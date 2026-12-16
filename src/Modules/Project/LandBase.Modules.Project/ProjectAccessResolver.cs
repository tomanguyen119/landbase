using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Authorization;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Project;

/// <summary>
/// Scope resolver for project-anchored data (05 §3.1, §3.3): a permission reaches a project when one of the actor's assignments of that
/// permission matches it (OR between assignments, AND between the dimensions of one assignment).
/// Slice 1 anchors legalEntityIds, projectIds and assignedProjects (members valid today ∪ project director). An assignment narrowed by a
/// dimension not anchored yet (subdivisionIds, departmentIds, salesChannels, agencyPartnerIds, own) matches nothing – fail closed, never
/// wider than granted. Row-level security (tenant + working legal entities) applies underneath.
/// </summary>
internal sealed class ProjectAccessResolver(IDbSession db, IGrantScopes grants, ICurrentUser me, IClock clock) : RepositoryBase(db), IProjectAccess
{
    private readonly Dictionary<string, ProjectAccess> _cache = new(StringComparer.Ordinal);

    public async Task<ProjectAccess> ForPermissionAsync(string permissionCode, CancellationToken ct = default)
    {
        if (_cache.TryGetValue(permissionCode, out var cached)) return cached;
        var scopes = Parse(grants.ScopesFor(permissionCode));
        ProjectAccess access;
        if (scopes.Count == 0) access = ProjectAccess.None;
        else if (scopes.Any(s => s.All)) access = new ProjectAccess(true, new HashSet<long>());
        else
        {
            var projects = (await QueryAsync<ProjectAnchor>(
                "SELECT Id, LegalEntityId, ProjectDirectorUserId FROM prj.Project WHERE IsDeleted = 0;")).ToList();
            var assigned = scopes.Any(s => s.AssignedProjects)
                ? (await QueryAsync<long>("""
                    SELECT ProjectId FROM prj.ProjectMember
                    WHERE UserId = @UserId AND ValidFrom <= @Today AND (ValidTo IS NULL OR ValidTo >= @Today);
                    """, new { me.UserId, Today = clock.BusinessToday })).ToHashSet()
                : [];
            foreach (var p in projects.Where(p => p.ProjectDirectorUserId == me.UserId)) assigned.Add(p.Id);
            access = new ProjectAccess(false, projects.Where(p => scopes.Any(s => Matches(s, p, assigned))).Select(p => p.Id).ToHashSet());
        }
        _cache[permissionCode] = access;
        return access;
    }

    internal sealed record ProjectAnchor(long Id, long LegalEntityId, long? ProjectDirectorUserId);

    /// <summary>Pure matching of one assignment scope against one project (unit-tested).</summary>
    internal static bool Matches(ScopeDocument s, ProjectAnchor p, IReadOnlySet<long> assignedProjectIds)
    {
        if (s.All) return true;
        if (s.SubdivisionIds is not null || s.DepartmentIds is not null || s.SalesChannels is not null || s.AgencyPartnerIds is not null || s.Own)
            return false;
        if (s.LegalEntityIds is not null && !s.LegalEntityIds.Contains(p.LegalEntityId)) return false;
        if (s.ProjectIds is not null && !s.ProjectIds.Contains(p.Id)) return false;
        if (s.AssignedProjects && !assignedProjectIds.Contains(p.Id)) return false;
        return s.LegalEntityIds is not null || s.ProjectIds is not null || s.AssignedProjects;
    }

    /// <summary>A stored scope that no longer parses grants nothing (it was validated when assigned).</summary>
    private static List<ScopeDocument> Parse(IEnumerable<string> json)
    {
        var list = new List<ScopeDocument>();
        foreach (var j in json)
        {
            try { list.Add(ScopeDocument.Parse(j)); }
            catch (ValidationException) { }
        }
        return list;
    }
}
