using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Rules;

public sealed record RuleDefinitionDto(string RuleCode, string Category, string Name, string Description, string ValueSchemaJson, string AllowedScopes,
    string OwnerModule, bool BlockingWhenMissing);
public sealed record RuleVersionDto(long Id, string RuleCode, long? ScopeLegalEntityId, long? ScopeProjectId, long? ScopePropertyTypeId,
    string? ScopeTransactionKind, string ValueJson, string? LegalReference, int VersionNo, DateOnly EffectiveFrom, DateOnly? EffectiveTo, string Status,
    long? CreatedBy, DateTime CreatedAt, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? ChangeNote);
public sealed record RuleVersionFilter(string? RuleCode, string? Status, long? ScopeLegalEntityId, long? ScopeProjectId, DateOnly? EffectiveOn);
public sealed record RulePreview(string RuleCode, long VersionId, int VersionNo, string ValueJson, int Specificity, string Reason,
    DateOnly EffectiveFrom, DateOnly? EffectiveTo, string? LegalReference);
public sealed record RuleEvaluationDto(long Id, string RuleCode, long VersionId, string EntityType, long EntityId, string ContextJson, string ResultJson,
    long? EvaluatedBy, DateTime CreatedAt);

/// <summary>Read side of the Business Rule Registry (06 §3.3). All reads are tenant-scoped by RLS and require core.rule.view.</summary>
public sealed class RuleQueries(IDbSession db, IPermissionChecker permissions, IBusinessRules rules) : RepositoryBase(db)
{
    private const string VersionColumns = """
        v.Id, d.RuleCode, v.ScopeLegalEntityId, v.ScopeProjectId, v.ScopePropertyTypeId, v.ScopeTransactionKind, v.ValueJson, v.LegalReference,
        v.VersionNo, v.EffectiveFrom, v.EffectiveTo, v.Status, v.CreatedBy, v.CreatedAt, v.SubmittedBy, v.SubmittedAt, v.ApprovedBy, v.ApprovedAt,
        v.ChangeNote
        """;

    public async Task<IReadOnlyList<RuleDefinitionDto>> DefinitionsAsync(string? category, string? ownerModule)
    {
        permissions.Ensure(PlatformPermissions.RuleView);
        return (await QueryAsync<RuleDefinitionDto>("""
            SELECT RuleCode, Category, Name, Description, ValueSchemaJson, AllowedScopes, OwnerModule, BlockingWhenMissing
            FROM core.BusinessRuleDefinition
            WHERE (@category IS NULL OR Category = @category) AND (@ownerModule IS NULL OR OwnerModule = @ownerModule)
            ORDER BY RuleCode;
            """, new { category, ownerModule })).ToList();
    }

    public async Task<IReadOnlyList<RuleVersionDto>> VersionsAsync(RuleVersionFilter f)
    {
        permissions.Ensure(PlatformPermissions.RuleView);
        return (await QueryAsync<RuleVersionDto>($"""
            SELECT TOP (500) {VersionColumns}
            FROM core.BusinessRuleVersion v JOIN core.BusinessRuleDefinition d ON d.Id = v.DefinitionId
            WHERE v.IsDeleted = 0
              AND (@RuleCode IS NULL OR d.RuleCode = @RuleCode) AND (@Status IS NULL OR v.Status = @Status)
              AND (@ScopeLegalEntityId IS NULL OR v.ScopeLegalEntityId = @ScopeLegalEntityId)
              AND (@ScopeProjectId IS NULL OR v.ScopeProjectId = @ScopeProjectId)
              AND (@EffectiveOn IS NULL OR (v.EffectiveFrom <= @EffectiveOn AND (v.EffectiveTo IS NULL OR v.EffectiveTo >= @EffectiveOn)))
            ORDER BY d.RuleCode, v.ScopeLegalEntityId, v.ScopeProjectId, v.VersionNo DESC;
            """, f)).ToList();
    }

    public async Task<RuleVersionDto> VersionAsync(long id)
    {
        permissions.Ensure(PlatformPermissions.RuleView);
        return await FirstAsync<RuleVersionDto>($"""
            SELECT {VersionColumns} FROM core.BusinessRuleVersion v JOIN core.BusinessRuleDefinition d ON d.Id = v.DefinitionId
            WHERE v.Id = @id AND v.IsDeleted = 0;
            """, new { id }) ?? throw new NotFoundException("Phiên bản quy tắc", id);
    }

    /// <summary>Which version would apply, and why. Writes no evaluation evidence.</summary>
    public async Task<RulePreview> PreviewAsync(string ruleCode, RuleScope scope, DateOnly businessDate, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.RuleView);
        var r = await rules.RequireAsync(ruleCode, scope, businessDate, ct);
        var reason = r.Specificity == 0 ? "Phiên bản áp dụng toàn tenant (không có phiên bản cụ thể hơn)."
            : $"Phiên bản cụ thể nhất khớp phạm vi (độ cụ thể {r.Specificity}: dự án 8, loại sản phẩm 4, loại giao dịch 2, pháp nhân 1).";
        return new RulePreview(r.RuleCode, r.VersionId, r.VersionNo, r.ValueJson, r.Specificity, reason, r.EffectiveFrom, r.EffectiveTo, r.LegalReference);
    }

    /// <summary>Blocking rule codes with no approved, effective version for the scope and date (go-live checklist).</summary>
    public async Task<IReadOnlyList<RuleDefinitionDto>> CoverageGapsAsync(RuleScope scope, DateOnly onDate, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.RuleView);
        var gaps = new List<RuleDefinitionDto>();
        foreach (var d in await DefinitionsAsync(null, null))
            if (d.BlockingWhenMissing && await rules.ResolveAsync(d.RuleCode, scope, onDate, ct) is null) gaps.Add(d);
        return gaps;
    }

    public async Task<IReadOnlyList<RuleEvaluationDto>> EvaluationsAsync(string entityType, long entityId)
    {
        permissions.Ensure(PlatformPermissions.RuleView);
        return (await QueryAsync<RuleEvaluationDto>("""
            SELECT TOP (500) Id, RuleCode, VersionId, EntityType, EntityId, ContextJson, ResultJson, EvaluatedBy, CreatedAt
            FROM core.BusinessRuleEvaluation WHERE EntityType = @entityType AND EntityId = @entityId ORDER BY Id DESC;
            """, new { entityType, entityId })).ToList();
    }
}
