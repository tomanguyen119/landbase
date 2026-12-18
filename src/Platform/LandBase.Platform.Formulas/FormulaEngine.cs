using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.Platform.Formulas.Engine;
using LandBase.SharedKernel;

namespace LandBase.Platform.Formulas;

/// <summary>
/// <see cref="IFormulaEngine"/> for modules (ADR-091): approved version by code, date and scope; a snapshot in core.FormulaEvaluation when the
/// caller names its source document. No permission check here – the calling module checked its own operation.
/// </summary>
internal sealed class FormulaEngine(IDbSession db, IDataContextAccessor ctx, FormulaStore store) : RepositoryBase(db), IFormulaEngine
{
    public async Task<FormulaResult> EvaluateAsync(FormulaEvaluationRequest r, CancellationToken ct = default)
    {
        var code = (r.FormulaCode ?? "").Trim().ToUpperInvariant();
        var rows = await store.CandidatesAsync(code, r.AsOf, r.LegalEntityId, r.ProjectId);
        if (rows.Count == 0)
            throw new BusinessRuleException("FORMULA_NOT_CONFIGURED",
                $"Công thức '{code}' chưa có phiên bản đã duyệt có hiệu lực ngày {r.AsOf:dd/MM/yyyy} cho phạm vi này.",
                new Dictionary<string, string[]> { ["formulaCode"] = [code] });
        var (env, vars) = await store.EnvironmentAsync(activeOnly: false);
        var candidates = rows.Select(v => ((VersionRow?)v, FormulaStore.CompileOrThrow(v, env))).ToList();
        var inputs = (r.Inputs ?? new Dictionary<string, object?>()).ToDictionary(kv => kv.Key.Trim().ToUpperInvariant(), kv => kv.Value, StringComparer.Ordinal);
        var outcome = await store.RunAsync(candidates, r.AsOf, r.LegalEntityId, r.ProjectId, inputs, r.EntityRefs, env, vars, null, ct,
            systemValues: r.SystemValues);
        long? snapshotId = null;
        if (!string.IsNullOrWhiteSpace(r.SourceType) && r.SourceId is { } sourceId)
            snapshotId = await Db.InTransactionAsync(() => SaveSnapshotAsync(outcome, r.AsOf, r.LegalEntityId, r.ProjectId, r.SourceType.Trim(), sourceId), ct: ct);
        return new FormulaResult(outcome.Root.Code, outcome.Root.VersionId, outcome.Root.VersionNo, FTypes.Code(outcome.Root.ResultType), outcome.Value,
            snapshotId, outcome.Inputs, outcome.Trace);
    }

    /// <summary>Append-only snapshot (UPDATE / DELETE denied to the runtime account, V155).</summary>
    internal async Task<long> SaveSnapshotAsync(EvalOutcome o, DateOnly asOf, long? legalEntityId, long? projectId, string sourceType, long sourceId)
    {
        var c = ctx.Current;
        if (c.TenantId is null) throw new UnauthorizedException();
        if (sourceType.Length > 100) throw ValidationException.For("sourceType", "Tối đa 100 ký tự.");
        var inputs = o.Inputs.ToDictionary(kv => kv.Key, kv => new FormulaJson.StoredInput(kv.Value.Type, FTypes.Display(kv.Value.Value), kv.Value.Origin));
        var deps = new FormulaJson.StoredDependencies(FormulaJson.Store(o.Root), o.Nested.Select(FormulaJson.Store).ToList());
        return await ScalarAsync<long>("""
            INSERT core.FormulaEvaluation (TenantId, FormulaId, VersionId, FormulaCode, VersionNo, ExpressionText, ConditionText, AsOfDate, ScopeLegalEntityId,
                ScopeProjectId, ResultType, ResultValue, InputsJson, DependenciesJson, TraceJson, SourceType, SourceId, EvaluatedBy)
            OUTPUT inserted.Id
            VALUES (@TenantId, @FormulaId, @VersionId, @FormulaCode, @VersionNo, @Expression, @Condition, @AsOf, @LegalEntityId, @ProjectId, @ResultType,
                @ResultValue, @InputsJson, @DependenciesJson, @TraceJson, @SourceType, @SourceId, @UserId);
            """, new
        {
            c.TenantId, FormulaId = o.RootRow!.FormulaId, VersionId = o.Root.VersionId, FormulaCode = o.Root.Code, o.Root.VersionNo, o.Root.Expression,
            Condition = o.Root.ConditionText, AsOf = asOf, LegalEntityId = legalEntityId, ProjectId = projectId, ResultType = FTypes.Code(o.Root.ResultType),
            ResultValue = FTypes.Display(o.Value), InputsJson = FormulaJson.Serialize(inputs), DependenciesJson = FormulaJson.Serialize(deps),
            TraceJson = FormulaJson.Serialize(new { steps = o.Trace, truncated = o.TraceTruncated }), SourceType = sourceType, SourceId = sourceId,
            c.UserId,
        });
    }
}
