using System.Text.Json;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.Platform.Formulas.Engine;
using LandBase.SharedKernel;

namespace LandBase.Platform.Formulas;

/// <summary>Unsaved text from the builder.</summary>
public sealed record FormulaDraftText(string? FormulaCode, string? Expression, string? ConditionExpression, string? ResultType, int? ResultDecimals,
    string? RoundingMode);

public sealed record ValidateRequest(string? FormulaCode, string? Expression, string? ConditionExpression, string? ResultType, int? ResultDecimals,
    string? RoundingMode);

public sealed record ValidateResult(bool Ok, string? ExpressionType, IReadOnlyList<FormulaDiagnostic> ExpressionErrors,
    IReadOnlyList<FormulaDiagnostic> ConditionErrors, IReadOnlyList<string> Variables, IReadOnlyList<string> Formulas);

/// <param name="VersionId">Any version (draft included) – simulated as written.</param>
/// <param name="FormulaCode">Without version / draft: the approved version for the date and scope, as the engine would choose it.</param>
public sealed record SimulateRequest(long? VersionId, string? FormulaCode, FormulaDraftText? Draft, DateOnly? AsOf, long? LegalEntityId, long? ProjectId,
    IReadOnlyDictionary<string, JsonElement>? Inputs, IReadOnlyDictionary<string, long>? EntityRefs);

public sealed record SimulationResult(bool Ok, string? FormulaCode, long? VersionId, int? VersionNo, string? VersionStatus, string? ResultType, string? Value,
    bool? Applies, IReadOnlyDictionary<string, FormulaJson.StoredInput>? Inputs, IReadOnlyList<FormulaTraceStep> Trace, bool TraceTruncated, int Steps,
    string? ErrorCode, string? ErrorMessage, IReadOnlyDictionary<string, string[]>? ErrorDetails);

public sealed record CompareRequest(long VersionIdA, long VersionIdB, DateOnly? AsOf, long? LegalEntityId, long? ProjectId,
    IReadOnlyDictionary<string, JsonElement>? Inputs, IReadOnlyDictionary<string, long>? EntityRefs);

public sealed record CompareResult(SimulationResult A, SimulationResult B, bool SameValue, decimal? Difference);

public sealed record EdgeCase(string Scenario, string? Variable, DateOnly AsOf, bool? InEffect, bool Ok, string? Value, string? ErrorCode, string? ErrorMessage);

public sealed record ReplayResult(long SnapshotId, string? StoredValue, string? ReplayedValue, bool Identical, IReadOnlyList<FormulaTraceStep> Trace,
    string? ErrorCode, string? ErrorMessage);

/// <summary>
/// "Formula Simulator" (ADR-091): syntax check, trial run with the step trace, two versions side by side, edge cases (zero, missing, negative,
/// boundary dates) and replay of a stored snapshot. Nothing is stored. Variables guarded by an access permission need that permission.
/// </summary>
public sealed class FormulaSimulator(IDbSession db, IDataContextAccessor ctx, IPermissionChecker permissions, IClock clock, FormulaStore store,
    FormulaQueries queries) : RepositoryBase(db)
{
    public async Task<ValidateResult> ValidateAsync(ValidateRequest r)
    {
        if (!permissions.Has(PlatformPermissions.FormulaManage)) permissions.Ensure(PlatformPermissions.FormulaSimulate);
        var code = string.IsNullOrWhiteSpace(r.FormulaCode) ? "DRAFT" : r.FormulaCode.Trim().ToUpperInvariant();
        FType type = FType.Decimal;
        if (r.ResultType is not null && !FTypes.TryParse(r.ResultType, out type)) throw ValidationException.For("resultType", "Kiểu kết quả không hợp lệ.");
        var (env, _) = await store.EnvironmentAsync(activeOnly: true);
        var c = FormulaCompiler.Compile(code, 0, 0, r.Expression, r.ConditionExpression, type, r.ResultDecimals, r.RoundingMode, env);
        var exprErrors = c.ExpressionErrors.ToList();
        if (c.Ok && c.Formulas.Count > 0 && code != "DRAFT")
        {
            try { await store.EnsureNoCycleAsync(code, c.Formulas); }
            catch (BusinessRuleException e) when (e.Code == "FORMULA_CYCLE")
            {
                exprErrors.Add(new FormulaDiagnostic("FORMULA_CYCLE", e.Message, 0, (r.Expression ?? "").Length));
            }
        }
        return new ValidateResult(exprErrors.Count == 0 && c.ConditionErrors.Count == 0, c.ExpressionType is { } t ? FTypes.Code(t) : null, exprErrors,
            c.ConditionErrors, c.Variables.Order(StringComparer.Ordinal).ToList(), c.Formulas.Order(StringComparer.Ordinal).ToList());
    }

    public async Task<SimulationResult> SimulateAsync(SimulateRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.FormulaSimulate);
        var asOf = r.AsOf ?? clock.BusinessToday;
        var inputs = FormulaJson.Inputs(r.Inputs);
        return await RunAsync(r.VersionId, r.FormulaCode, r.Draft, asOf, r.LegalEntityId, r.ProjectId, inputs, r.EntityRefs, ct);
    }

    public async Task<CompareResult> CompareAsync(CompareRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.FormulaSimulate);
        var asOf = r.AsOf ?? clock.BusinessToday;
        var inputs = FormulaJson.Inputs(r.Inputs);
        var a = await RunAsync(r.VersionIdA, null, null, asOf, r.LegalEntityId, r.ProjectId, inputs, r.EntityRefs, ct);
        var b = await RunAsync(r.VersionIdB, null, null, asOf, r.LegalEntityId, r.ProjectId, inputs, r.EntityRefs, ct);
        decimal? diff = a.Ok && b.Ok && decimal.TryParse(a.Value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var x)
                        && decimal.TryParse(b.Value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var y)
            ? y - x : null;
        return new CompareResult(a, b, a.Ok && b.Ok && a.Value == b.Value, diff);
    }

    /// <summary>
    /// Runs the base inputs, then each variable at 0, negative and missing, then the boundary dates of the version's effective range.
    /// At most 80 scenarios. Each outcome is a value or the error the engine would raise.
    /// </summary>
    public async Task<IReadOnlyList<EdgeCase>> EdgeCasesAsync(SimulateRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.FormulaSimulate);
        var asOf = r.AsOf ?? clock.BusinessToday;
        var inputs = FormulaJson.Inputs(r.Inputs);
        var (_, compiled, row) = await TargetAsync(r.VersionId, r.FormulaCode, r.Draft, asOf, r.LegalEntityId, r.ProjectId);
        var vars = (await store.VariablesAsync()).ToDictionary(v => v.VariableCode, StringComparer.Ordinal);
        var used = FormulaStore.VariablesOf(compiled).Where(vars.ContainsKey).Order(StringComparer.Ordinal).ToList();
        var list = new List<EdgeCase>();
        async Task Add(string scenario, string? variable, Dictionary<string, object?> values, DateOnly date)
        {
            if (list.Count >= 80) return;
            bool? inEffect = row is null ? null : row.EffectiveFrom <= date && (row.EffectiveTo is null || row.EffectiveTo >= date);
            var s = await RunAsync(r.VersionId, r.FormulaCode, r.Draft, date, r.LegalEntityId, r.ProjectId, values, r.EntityRefs, ct);
            list.Add(new EdgeCase(scenario, variable, date, inEffect, s.Ok, s.Value, s.ErrorCode, s.ErrorMessage));
        }
        await Add("BASE", null, inputs, asOf);
        foreach (var code in used)
        {
            var v = vars[code];
            if (FTypes.IsNumeric(v.Type))
            {
                await Add("ZERO", code, new Dictionary<string, object?>(inputs) { [code] = 0m }, asOf);
                var current = inputs.TryGetValue(code, out var raw) && FTypes.TryCoerce(raw, v.Type, out var cv, out _) && cv is decimal d && d != 0 ? d : 1m;
                await Add("NEGATIVE", code, new Dictionary<string, object?>(inputs) { [code] = -Math.Abs(current) }, asOf);
            }
            var without = new Dictionary<string, object?>(inputs);
            without.Remove(code);
            await Add("MISSING", code, without, asOf);
        }
        if (row is not null)
        {
            await Add("BEFORE_EFFECTIVE_FROM", null, inputs, row.EffectiveFrom.AddDays(-1));
            await Add("EFFECTIVE_FROM", null, inputs, row.EffectiveFrom);
            if (row.EffectiveTo is { } to)
            {
                await Add("EFFECTIVE_TO", null, inputs, to);
                await Add("AFTER_EFFECTIVE_TO", null, inputs, to.AddDays(1));
            }
        }
        return list;
    }

    /// <summary>Re-runs a stored snapshot from its own stored texts and inputs (not from today's dictionary or versions) and compares the result.</summary>
    public async Task<ReplayResult> ReplayAsync(long snapshotId)
    {
        permissions.Ensure(PlatformPermissions.FormulaSimulate);
        var s = await queries.SnapshotRowAsync(snapshotId);
        var inputs = JsonSerializer.Deserialize<Dictionary<string, FormulaJson.StoredInput>>(s.InputsJson, FormulaJson.Options) ?? [];
        var hidden = (await store.VariablesAsync()).Where(v => v.AccessPermission is not null && inputs.ContainsKey(v.VariableCode) && !permissions.Has(v.AccessPermission));
        if (hidden.Any()) throw new AccessDeniedException("FORMULA_VARIABLE_FORBIDDEN", "Ảnh chụp có biến bạn không được xem.");
        var deps = JsonSerializer.Deserialize<FormulaJson.StoredDependencies>(s.DependenciesJson ?? "null", FormulaJson.Options)
                   ?? throw new BusinessRuleException("FORMULA_SNAPSHOT_INCOMPLETE", "Ảnh chụp thiếu thông tin công thức.");
        try
        {
            var all = new[] { deps.Root }.Concat(deps.Nested).ToList();
            var env = new TypeEnvironment(inputs.ToDictionary(kv => kv.Key, kv => FTypes.Parse(kv.Value.Type), StringComparer.Ordinal),
                all.ToDictionary(f => f.Code, f => FTypes.Parse(f.ResultType), StringComparer.Ordinal));
            var compiled = all.Select(f =>
            {
                var c = FormulaCompiler.Compile(f.Code, f.VersionId, f.VersionNo, f.Expression, f.Condition, FTypes.Parse(f.ResultType), f.Decimals, f.RoundingMode, env);
                return c.Formula ?? throw new BusinessRuleException("FORMULA_INVALID", $"Không dựng lại được công thức {f.Code}.");
            }).ToDictionary(c => c.Code, StringComparer.Ordinal);
            var values = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var (k, v) in inputs)
            {
                FTypes.TryCoerce(v.Value, FTypes.Parse(v.Type), out var value, out _);
                values[k] = value;
            }
            var interp = new Interpreter(values, s.AsOfDate, code => compiled.GetValueOrDefault(code));
            var result = FTypes.Display(interp.Run(compiled[deps.Root.Code]));
            return new ReplayResult(s.Id, s.ResultValue, result, result == s.ResultValue, interp.Trace, null, null);
        }
        catch (FormulaRuntimeException e)
        {
            return new ReplayResult(s.Id, s.ResultValue, null, false, [], e.Code, e.Message);
        }
    }

    // ------------------------------------------------------------------------------------------------------------------ helpers

    private async Task<(TypeEnvironment Env, CompiledFormula Compiled, VersionRow? Row)> TargetAsync(long? versionId, string? formulaCode, FormulaDraftText? draft,
        DateOnly asOf, long? legalEntityId, long? projectId)
    {
        var (env, _) = await store.EnvironmentAsync(activeOnly: false);
        if (versionId is { } id)
        {
            var row = await store.VersionAsync(id);
            if (row is null || (row.ScopeLegalEntityId is { } le && !ctx.Current.LegalEntityIds.Contains(le))) throw new NotFoundException("Phiên bản công thức", id);
            return (env, FormulaStore.CompileOrThrow(row, env), row);
        }
        if (draft is not null)
        {
            var code = string.IsNullOrWhiteSpace(draft.FormulaCode) ? "DRAFT" : draft.FormulaCode.Trim().ToUpperInvariant();
            FType type = FType.Decimal;
            if (draft.ResultType is not null && !FTypes.TryParse(draft.ResultType, out type)) throw ValidationException.For("draft.resultType", "Kiểu kết quả không hợp lệ.");
            var c = FormulaCompiler.Compile(code, 0, 0, draft.Expression, draft.ConditionExpression, type, draft.ResultDecimals, draft.RoundingMode, env);
            if (c.Formula is null)
                throw new ValidationException("Công thức chưa hợp lệ.", new Dictionary<string, string[]>
                {
                    ["expression"] = c.ExpressionErrors.Select(FormulaAdministration.Describe).Concat(c.ConditionErrors.Select(FormulaAdministration.Describe)).ToArray(),
                });
            return (env, c.Formula, null);
        }
        var code2 = (formulaCode ?? "").Trim().ToUpperInvariant();
        if (code2.Length == 0) throw ValidationException.For("versionId", "Chọn phiên bản, mã công thức hoặc nhập biểu thức.");
        var rows = await store.CandidatesAsync(code2, asOf, legalEntityId, projectId);
        if (rows.Count == 0)
            throw new BusinessRuleException("FORMULA_NOT_CONFIGURED", $"Công thức '{code2}' chưa có phiên bản đã duyệt có hiệu lực ngày {asOf:dd/MM/yyyy}.");
        return (env, FormulaStore.CompileOrThrow(rows[0], env), rows[0]);
    }

    private async Task<SimulationResult> RunAsync(long? versionId, string? formulaCode, FormulaDraftText? draft, DateOnly asOf, long? legalEntityId,
        long? projectId, IReadOnlyDictionary<string, object?> inputs, IReadOnlyDictionary<string, long>? entityRefs, CancellationToken ct)
    {
        CompiledFormula? target = null;
        VersionRow? row = null;
        try
        {
            var (env, compiled, r) = await TargetAsync(versionId, formulaCode, draft, asOf, legalEntityId, projectId);
            target = compiled;
            row = r;
            var vars = await store.VariablesAsync();
            List<(VersionRow?, CompiledFormula)> candidates;
            var byEngine = versionId is null && draft is null;
            if (byEngine)
            {
                var rows = await store.CandidatesAsync(compiled.Code, asOf, legalEntityId, projectId);
                candidates = rows.Select(x => ((VersionRow?)x, FormulaStore.CompileOrThrow(x, env))).ToList();
            }
            else candidates = [(row, compiled)];
            var o = await store.RunAsync(candidates, asOf, legalEntityId, projectId, inputs, entityRefs, env, vars, CheckAccess, ct,
                evaluateEvenIfNotApplicable: !byEngine);
            return new SimulationResult(true, o.Root.Code, o.RootRow?.Id, o.RootRow?.VersionNo, o.RootRow?.Status, FTypes.Code(o.Root.ResultType),
                FTypes.Display(o.Value), o.Applies,
                o.Inputs.ToDictionary(kv => kv.Key, kv => new FormulaJson.StoredInput(kv.Value.Type, FTypes.Display(kv.Value.Value), kv.Value.Origin)),
                o.Trace, o.TraceTruncated, o.Steps, null, null, null);
        }
        catch (Exception e) when (e is BusinessRuleException or ValidationException)
        {
            var app = (AppException)e;
            return new SimulationResult(false, target?.Code, row?.Id, row?.VersionNo, row?.Status, target is null ? null : FTypes.Code(target.ResultType), null, null,
                null, [], false, 0, app.Code, app.Message, app.Details);
        }
    }

    private void CheckAccess(IReadOnlyCollection<VariableRow> used)
    {
        var denied = used.Where(v => v.AccessPermission is not null && !permissions.Has(v.AccessPermission)).Select(v => v.VariableCode).ToList();
        if (denied.Count > 0)
            throw new AccessDeniedException("FORMULA_VARIABLE_FORBIDDEN", $"Bạn không có quyền dùng biến: {string.Join(", ", denied)}.");
    }
}
