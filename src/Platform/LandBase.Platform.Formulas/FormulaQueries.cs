using System.Text.Json;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.Platform.Formulas.Engine;
using LandBase.SharedKernel;

namespace LandBase.Platform.Formulas;

public sealed record FormulaVariableView(long Id, string Code, string Name, string? Description, string DataType, string? Unit, string SourceType,
    string? SystemFieldKey, string? DefaultValue, IReadOnlyList<string>? AllowedValues, bool IsRequired, string? AccessPermission, bool IsActive,
    string RowVersion);

public sealed record FormulaListItem(long Id, string Code, string Name, string GroupCode, string ResultType, string? Unit, bool IsActive, int LatestVersionNo,
    int? CurrentVersionNo, int DraftCount, int PendingCount, DateTime? UpdatedAt);

public sealed record FormulaVersionView(long Id, long FormulaId, string FormulaCode, string GroupCode, string ResultType, int VersionNo, string Expression,
    string? ConditionExpression, long? ScopeLegalEntityId, long? ScopeProjectId, DateOnly EffectiveFrom, DateOnly? EffectiveTo, int? ResultDecimals,
    string RoundingMode, string? LegalBasis, string? ChangeNote, IReadOnlyList<string> Variables, IReadOnlyList<string> References, long? SourceVersionId,
    string Status, long? CreatedBy, DateTime CreatedAt, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, long? ExpiredBy,
    DateTime? ExpiredAt, string? ReturnNote, string RowVersion)
{
    /// <summary>ADR-094 (BQ-202): why the version was retired ("cho hết hiệu lực").</summary>
    public string? ExpireReason { get; init; }
}

public sealed record FormulaDetailView(long Id, string Code, string Name, string GroupCode, string? Description, string ResultType, string? Unit, bool IsActive,
    int LatestVersionNo, string RowVersion, IReadOnlyList<FormulaVersionView> Versions);

public sealed record FormulaSnapshotItem(long Id, string FormulaCode, long VersionId, int VersionNo, DateOnly AsOfDate, string ResultType, string? ResultValue,
    string SourceType, long SourceId, long? EvaluatedBy, DateTime CreatedAt);

public sealed record FormulaSnapshotView(long Id, string FormulaCode, long VersionId, int VersionNo, string Expression, string? Condition, DateOnly AsOfDate,
    long? ScopeLegalEntityId, long? ScopeProjectId, string ResultType, string? ResultValue, IReadOnlyDictionary<string, FormulaJson.StoredInput> Inputs,
    JsonElement? Dependencies, IReadOnlyList<FormulaTraceStep> Trace, bool TraceTruncated, string SourceType, long SourceId, long? EvaluatedBy, DateTime CreatedAt);

/// <summary>Reads of the formula engine (core.formula.view). Versions scoped to a legal entity outside the user's working context are invisible.</summary>
public sealed class FormulaQueries(IDbSession db, IDataContextAccessor ctx, IPermissionChecker permissions, FormulaStore store) : RepositoryBase(db)
{
    private IReadOnlyList<long> Les => ctx.Current.LegalEntityIds;

    public async Task<IReadOnlyList<FormulaVariableView>> VariablesAsync(bool includeInactive)
    {
        permissions.Ensure(PlatformPermissions.FormulaView);
        return (await store.VariablesAsync()).Where(v => includeInactive || v.IsActive).Select(View).ToList();
    }

    public async Task<FormulaVariableView> VariableAsync(long id)
    {
        permissions.Ensure(PlatformPermissions.FormulaView);
        return (await store.VariablesAsync()).Where(v => v.Id == id).Select(View).FirstOrDefault() ?? throw new NotFoundException("Biến công thức", id);
    }

    private static FormulaVariableView View(VariableRow v) => new(v.Id, v.VariableCode, v.Name, v.Description, v.DataType, v.Unit, v.SourceType,
        v.SystemFieldKey, v.DefaultValue, v.AllowedValues, v.IsRequired, v.AccessPermission, v.IsActive, Convert.ToBase64String(v.RowVersion));

    public async Task<IReadOnlyList<FormulaListItem>> FormulasAsync(string? group, string? search, DateOnly today)
    {
        permissions.Ensure(PlatformPermissions.FormulaView);
        return (await QueryAsync<FormulaListItem>("""
            SELECT f.Id, f.FormulaCode AS Code, f.Name, f.GroupCode, f.ResultType, f.Unit, f.IsActive, f.LatestVersionNo,
                   (SELECT MAX(v.VersionNo) FROM core.FormulaVersion v WHERE v.FormulaId = f.Id AND v.IsDeleted = 0 AND v.Status = 'APPROVED'
                      AND v.EffectiveFrom <= @today AND (v.EffectiveTo IS NULL OR v.EffectiveTo >= @today)
                      AND (v.ScopeLegalEntityId IS NULL OR v.ScopeLegalEntityId IN @Les)) AS CurrentVersionNo,
                   (SELECT COUNT(*) FROM core.FormulaVersion v WHERE v.FormulaId = f.Id AND v.IsDeleted = 0 AND v.Status = 'DRAFT') AS DraftCount,
                   (SELECT COUNT(*) FROM core.FormulaVersion v WHERE v.FormulaId = f.Id AND v.IsDeleted = 0 AND v.Status = 'PENDING') AS PendingCount,
                   ISNULL(f.UpdatedAt, f.CreatedAt) AS UpdatedAt
            FROM core.Formula f
            WHERE f.IsDeleted = 0 AND (@group IS NULL OR f.GroupCode = @group)
              AND (@search IS NULL OR f.FormulaCode LIKE @search OR f.Name LIKE @search)
            ORDER BY f.GroupCode, f.FormulaCode;
            """, new { group = string.IsNullOrWhiteSpace(group) ? null : group.Trim().ToUpperInvariant(), search = Like(search), today, Les = LesOrNone }))
            .ToList();
    }

    private IReadOnlyList<long> LesOrNone => Les.Count == 0 ? [-1] : Les;

    public async Task<FormulaDetailView> FormulaAsync(long id)
    {
        permissions.Ensure(PlatformPermissions.FormulaView);
        var f = await FirstAsync<FormulaRow>("""
            SELECT Id, FormulaCode, Name, GroupCode, Description, ResultType, Unit, LatestVersionNo, IsActive, RowVersion
            FROM core.Formula WHERE Id = @id AND IsDeleted = 0;
            """, new { id }) ?? throw new NotFoundException("Công thức", id);
        var versions = (await QueryAsync<VersionRow>(FormulaStore.VersionSelect + "\n" + """

             WHERE v.FormulaId = @id AND v.IsDeleted = 0 AND (v.ScopeLegalEntityId IS NULL OR v.ScopeLegalEntityId IN @Les)
             ORDER BY v.VersionNo DESC;
             """, new { id, Les = LesOrNone })).Select(View).ToList();
        return new FormulaDetailView(f.Id, f.FormulaCode, f.Name, f.GroupCode, f.Description, f.ResultType, f.Unit, f.IsActive, f.LatestVersionNo,
            Convert.ToBase64String(f.RowVersion), versions);
    }

    public async Task<FormulaVersionView> VersionAsync(long id)
    {
        permissions.Ensure(PlatformPermissions.FormulaView);
        var v = await store.VersionAsync(id);
        if (v is null || (v.ScopeLegalEntityId is { } le && !Les.Contains(le))) throw new NotFoundException("Phiên bản công thức", id);
        return View(v);
    }

    internal static FormulaVersionView View(VersionRow v) => new(v.Id, v.FormulaId, v.FormulaCode, v.GroupCode, v.ResultType, v.VersionNo, v.Expression,
        v.ConditionExpression, v.ScopeLegalEntityId, v.ScopeProjectId, v.EffectiveFrom, v.EffectiveTo, v.ResultDecimals, v.RoundingMode, v.LegalBasis,
        v.ChangeNote, Codes(v.VariablesJson), Codes(v.ReferencesJson), v.SourceVersionId, v.Status, v.CreatedBy, v.CreatedAt, v.SubmittedBy, v.SubmittedAt,
        v.ApprovedBy, v.ApprovedAt, v.ExpiredBy, v.ExpiredAt, v.ReturnNote, Convert.ToBase64String(v.RowVersion)) { ExpireReason = v.ExpireReason };

    private static IReadOnlyList<string> Codes(string? json) => string.IsNullOrEmpty(json) ? [] : JsonSerializer.Deserialize<List<string>>(json) ?? [];

    // ------------------------------------------------------------------------------------------------------------------ snapshots

    public async Task<IReadOnlyList<FormulaSnapshotItem>> SnapshotsAsync(string? formulaCode, string? sourceType, long? sourceId, int take)
    {
        permissions.Ensure(PlatformPermissions.FormulaView);
        return (await QueryAsync<FormulaSnapshotItem>("""
            SELECT TOP (@take) Id, FormulaCode, VersionId, VersionNo, AsOfDate, ResultType, ResultValue, SourceType, SourceId, EvaluatedBy, CreatedAt
            FROM core.FormulaEvaluation
            WHERE (@formulaCode IS NULL OR FormulaCode = @formulaCode) AND (@sourceType IS NULL OR SourceType = @sourceType)
              AND (@sourceId IS NULL OR SourceId = @sourceId) AND (ScopeLegalEntityId IS NULL OR ScopeLegalEntityId IN @Les)
            ORDER BY Id DESC;
            """, new { take = Math.Clamp(take, 1, 500), formulaCode = string.IsNullOrWhiteSpace(formulaCode) ? null : formulaCode.Trim().ToUpperInvariant(),
            sourceType = string.IsNullOrWhiteSpace(sourceType) ? null : sourceType.Trim(), sourceId, Les = LesOrNone })).ToList();
    }

    internal sealed record SnapshotRow(long Id, long FormulaId, string FormulaCode, long VersionId, int VersionNo, string ExpressionText, string? ConditionText,
        DateOnly AsOfDate, long? ScopeLegalEntityId, long? ScopeProjectId, string ResultType, string? ResultValue, string InputsJson, string? DependenciesJson,
        string TraceJson, string SourceType, long SourceId, long? EvaluatedBy, DateTime CreatedAt);

    internal async Task<SnapshotRow> SnapshotRowAsync(long id)
    {
        var s = await FirstAsync<SnapshotRow>("""
            SELECT Id, FormulaId, FormulaCode, VersionId, VersionNo, ExpressionText, ConditionText, AsOfDate, ScopeLegalEntityId, ScopeProjectId, ResultType,
                   ResultValue, InputsJson, DependenciesJson, TraceJson, SourceType, SourceId, EvaluatedBy, CreatedAt
            FROM core.FormulaEvaluation WHERE Id = @id;
            """, new { id });
        if (s is null || (s.ScopeLegalEntityId is { } le && !Les.Contains(le))) throw new NotFoundException("Ảnh chụp lần tính", id);
        return s;
    }

    /// <summary>A stored evaluation. Values of variables guarded by an access permission the reader lacks are masked (inputs and trace).</summary>
    public async Task<FormulaSnapshotView> SnapshotAsync(long id)
    {
        permissions.Ensure(PlatformPermissions.FormulaView);
        var s = await SnapshotRowAsync(id);
        var inputs = JsonSerializer.Deserialize<Dictionary<string, FormulaJson.StoredInput>>(s.InputsJson, FormulaJson.Options) ?? [];
        var hidden = (await store.VariablesAsync())
            .Where(v => v.AccessPermission is not null && !permissions.Has(v.AccessPermission) && inputs.ContainsKey(v.VariableCode))
            .Select(v => v.VariableCode).ToHashSet(StringComparer.Ordinal);
        var masked = inputs.ToDictionary(kv => kv.Key, kv => hidden.Contains(kv.Key) ? kv.Value with { Value = "***" } : kv.Value);
        using var trace = JsonDocument.Parse(s.TraceJson);
        var steps = trace.RootElement.GetProperty("steps").Deserialize<List<FormulaTraceStep>>(FormulaJson.Options) ?? [];
        steps = steps.Select(t => t.Kind == "VARIABLE" && hidden.Contains(t.Text.Trim().ToUpperInvariant()) ? t with { Value = "***" } : t).ToList();
        var truncated = trace.RootElement.TryGetProperty("truncated", out var tr) && tr.ValueKind == JsonValueKind.True;
        JsonElement? deps = s.DependenciesJson is null ? null : JsonDocument.Parse(s.DependenciesJson).RootElement.Clone();
        return new FormulaSnapshotView(s.Id, s.FormulaCode, s.VersionId, s.VersionNo, s.ExpressionText, s.ConditionText, s.AsOfDate, s.ScopeLegalEntityId,
            s.ScopeProjectId, s.ResultType, s.ResultValue, masked, deps, steps, truncated, s.SourceType, s.SourceId, s.EvaluatedBy, s.CreatedAt);
    }

    // ------------------------------------------------------------------------------------------------------------------ catalogue

    public object Catalog()
    {
        permissions.Ensure(PlatformPermissions.FormulaView);
        var limits = FormulaLimits.Default;
        return new
        {
            groups = FormulaGroups.All.Select(g => new { code = g.Code, name = g.Name }),
            dataTypes = FTypes.Codes,
            roundingModes = FormulaRounding.Modes,
            functions = FormulaFunctions.All,
            operators = new[] { "+", "-", "*", "/", "%", "=", "<>", "<", "<=", ">", ">=", "AND", "OR", "NOT" },
            builtInVariables = new[] { new { code = TypeEnvironment.AsOfDate, dataType = "DATE", name = "Ngày tính" } },
            systemFields = store.SystemFields,
            limits = new { limits.MaxLength, limits.MaxNodes, limits.MaxDepth, limits.MaxCallDepth, limits.MaxSteps, limits.TimeoutMs },
            samples = FormulaSamples.All,
            sampleDisclaimer = FormulaSamples.Disclaimer,
        };
    }
}
