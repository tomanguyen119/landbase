using System.Text.Json;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.Platform.Formulas.Engine;
using LandBase.SharedKernel;

namespace LandBase.Platform.Formulas;

internal sealed record VariableRow(long Id, string VariableCode, string Name, string? Description, string DataType, string? Unit, string SourceType,
    string? SystemFieldKey, string? DefaultValue, string? AllowedValuesJson, bool IsRequired, string? AccessPermission, bool IsActive, byte[] RowVersion)
{
    public FType Type => FTypes.Parse(DataType);
    public IReadOnlyList<string>? AllowedValues => string.IsNullOrEmpty(AllowedValuesJson) ? null
        : JsonSerializer.Deserialize<List<string>>(AllowedValuesJson);
}

internal sealed record FormulaRow(long Id, string FormulaCode, string Name, string GroupCode, string? Description, string ResultType, string? Unit,
    int LatestVersionNo, bool IsActive, byte[] RowVersion);

internal sealed record VersionRow(long Id, long FormulaId, string FormulaCode, string GroupCode, string ResultType, int VersionNo, string Expression,
    string? ConditionExpression, long? ScopeLegalEntityId, long? ScopeProjectId, DateOnly EffectiveFrom, DateOnly? EffectiveTo, short? ResultDecimals,
    string RoundingMode, string? LegalBasis, string? ChangeNote, string? VariablesJson, string? ReferencesJson, long? SourceVersionId, string Status,
    long? CreatedBy, DateTime CreatedAt, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, long? ExpiredBy,
    DateTime? ExpiredAt, string? ReturnNote, byte[] RowVersion, string? ExpireReason = null);

/// <summary>A run of the engine: the version used, value, inputs with origin, nested formulas and the step trace.</summary>
internal sealed record EvalOutcome(CompiledFormula Root, VersionRow? RootRow, bool Applies, object? Value, IReadOnlyDictionary<string, FormulaInputValue> Inputs,
    IReadOnlyList<CompiledFormula> Nested, IReadOnlyList<FormulaTraceStep> Trace, bool TraceTruncated, int Steps);

public static class FormulaJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static object? FromJson(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Number => e.TryGetDecimal(out var d) ? d : e.GetDouble(),
        JsonValueKind.String => e.GetString(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => e.GetRawText(),
    };

    public static Dictionary<string, object?> Inputs(IReadOnlyDictionary<string, JsonElement>? raw) =>
        (raw ?? new Dictionary<string, JsonElement>()).ToDictionary(kv => kv.Key.Trim().ToUpperInvariant(), kv => FromJson(kv.Value), StringComparer.Ordinal);

    /// <summary>Stored snapshot form of one compiled formula (enough to run it again without the database).</summary>
    public sealed record StoredFormula(string Code, long VersionId, int VersionNo, string Expression, string? Condition, string ResultType, int? Decimals,
        string RoundingMode);

    public static StoredFormula Store(CompiledFormula f) =>
        new(f.Code, f.VersionId, f.VersionNo, f.Expression, f.ConditionText, FTypes.Code(f.ResultType), f.Decimals, f.RoundingMode);

    public sealed record StoredInput(string Type, string? Value, string Origin);
    public sealed record StoredDependencies(StoredFormula Root, IReadOnlyList<StoredFormula> Nested);
}

/// <summary>
/// Data access and the evaluation pipeline shared by the engine (<see cref="IFormulaEngine"/>), the simulator and the approval handler:
/// loads the dictionary, compiles versions, resolves the approved version for a date and scope, gathers nested formulas, resolves variable values
/// (input → system field → default → required error) and runs the interpreter.
/// </summary>
public sealed class FormulaStore(IDbSession db, IEnumerable<IFormulaFieldSource> fieldSources) : RepositoryBase(db)
{
    public const int MaxNestedFormulas = 50;

    public const string VersionSelect = """
        SELECT v.Id, v.FormulaId, f.FormulaCode, f.GroupCode, f.ResultType, v.VersionNo, v.Expression, v.ConditionExpression, v.ScopeLegalEntityId,
               v.ScopeProjectId, v.EffectiveFrom, v.EffectiveTo, v.ResultDecimals, v.RoundingMode, v.LegalBasis, v.ChangeNote, v.VariablesJson,
               v.ReferencesJson, v.SourceVersionId, v.Status, v.CreatedBy, v.CreatedAt, v.SubmittedBy, v.SubmittedAt, v.ApprovedBy, v.ApprovedAt,
               v.ExpiredBy, v.ExpiredAt, v.ReturnNote, v.RowVersion, v.ExpireReason
        FROM core.FormulaVersion v JOIN core.Formula f ON f.Id = v.FormulaId
        """;

    public IReadOnlyList<FormulaSystemField> SystemFields => fieldSources.SelectMany(s => s.Fields).OrderBy(f => f.Key).ToList();

    internal async Task<IReadOnlyList<VariableRow>> VariablesAsync() =>
        (await QueryAsync<VariableRow>("""
            SELECT Id, VariableCode, Name, Description, DataType, Unit, SourceType, SystemFieldKey, DefaultValue, AllowedValuesJson, IsRequired,
                   AccessPermission, IsActive, RowVersion
            FROM core.FormulaVariable WHERE IsDeleted = 0 ORDER BY VariableCode;
            """)).ToList();

    internal async Task<IReadOnlyDictionary<string, FType>> FormulaTypesAsync() =>
        (await QueryAsync<(string FormulaCode, string ResultType)>("SELECT FormulaCode, ResultType FROM core.Formula WHERE IsDeleted = 0"))
        .ToDictionary(x => x.FormulaCode, x => FTypes.Parse(x.ResultType), StringComparer.Ordinal);

    /// <param name="activeOnly">Saving / approving: only active variables may be used. Running: every variable, so approved formulas keep working
    /// after a variable is deactivated.</param>
    internal async Task<(TypeEnvironment Env, IReadOnlyList<VariableRow> Variables)> EnvironmentAsync(bool activeOnly)
    {
        var vars = await VariablesAsync();
        var env = new TypeEnvironment(vars.Where(v => !activeOnly || v.IsActive).ToDictionary(v => v.VariableCode, v => v.Type, StringComparer.Ordinal),
            await FormulaTypesAsync());
        return (env, vars);
    }

    internal Task<VersionRow?> VersionAsync(long id, bool lockRow = false) =>
        FirstAsync<VersionRow>(VersionSelect.Replace("FROM core.FormulaVersion v", lockRow ? "FROM core.FormulaVersion v WITH (UPDLOCK)" : "FROM core.FormulaVersion v")
            + " WHERE v.Id = @id AND v.IsDeleted = 0;", new { id });

    /// <summary>Approved versions of the code effective on the date for the scope, most specific first (project, legal entity, tenant).</summary>
    internal async Task<IReadOnlyList<VersionRow>> CandidatesAsync(string code, DateOnly asOf, long? legalEntityId, long? projectId) =>
        (await QueryAsync<VersionRow>(VersionSelect + "\n" + """

             WHERE f.FormulaCode = @code AND f.IsDeleted = 0 AND f.IsActive = 1 AND v.IsDeleted = 0 AND v.Status = 'APPROVED'
               AND v.EffectiveFrom <= @asOf AND (v.EffectiveTo IS NULL OR v.EffectiveTo >= @asOf)
               AND (v.ScopeLegalEntityId IS NULL OR v.ScopeLegalEntityId = @legalEntityId)
               AND (v.ScopeProjectId IS NULL OR v.ScopeProjectId = @projectId)
             ORDER BY CASE WHEN v.ScopeProjectId IS NULL THEN 0 ELSE 1 END DESC, CASE WHEN v.ScopeLegalEntityId IS NULL THEN 0 ELSE 1 END DESC,
                      v.EffectiveFrom DESC, v.VersionNo DESC;
             """, new { code, asOf, legalEntityId, projectId })).ToList();

    internal static CompileResult Compile(VersionRow v, TypeEnvironment env) =>
        FormulaCompiler.Compile(v.FormulaCode, v.Id, v.VersionNo, v.Expression, v.ConditionExpression, FTypes.Parse(v.ResultType), v.ResultDecimals,
            v.RoundingMode, env);

    internal static CompiledFormula CompileOrThrow(VersionRow v, TypeEnvironment env)
    {
        var r = Compile(v, env);
        if (r.Formula is not null) return r.Formula;
        var first = r.ExpressionErrors.Concat(r.ConditionErrors).First();
        throw new BusinessRuleException("FORMULA_INVALID", $"Công thức {v.FormulaCode} phiên bản {v.VersionNo} không hợp lệ: {first.Message}",
            new Dictionary<string, string[]> { ["formula"] = [v.FormulaCode], ["code"] = [first.Code], ["position"] = [first.Position.ToString()] });
    }

    /// <summary>
    /// Cycle check over the references declared by every non-expired version (draft, pending, approved) plus the candidate edges of
    /// <paramref name="code"/>: a formula that – directly or through others – calls itself is refused (FORMULA_CYCLE) at save, submit and approval.
    /// </summary>
    internal async Task EnsureNoCycleAsync(string code, IEnumerable<string> references, bool approvedOnly = false)
    {
        var graph = await ReferenceGraphAsync(approvedOnly);
        if (!graph.TryGetValue(code, out var own)) graph[code] = own = new HashSet<string>(StringComparer.Ordinal);
        own.UnionWith(references);
        var path = FindPath(graph, code);
        if (path is not null)
            throw new BusinessRuleException("FORMULA_CYCLE", $"Tham chiếu vòng giữa các công thức: {string.Join(" → ", path)}.",
                new Dictionary<string, string[]> { ["path"] = path.ToArray() });
    }

    /// <summary>FORMULA() reference graph of every non-expired version (or only approved ones): formula code → codes it calls.</summary>
    internal async Task<Dictionary<string, HashSet<string>>> ReferenceGraphAsync(bool approvedOnly = false)
    {
        var rows = await QueryAsync<(string FormulaCode, string? ReferencesJson)>($"""
            SELECT f.FormulaCode, v.ReferencesJson FROM core.FormulaVersion v JOIN core.Formula f ON f.Id = v.FormulaId
            WHERE v.IsDeleted = 0 AND v.ReferencesJson IS NOT NULL AND {(approvedOnly ? "v.Status = 'APPROVED'" : "v.Status <> 'EXPIRED'")};
            """);
        var graph = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var (c, json) in rows)
        {
            var refs = JsonSerializer.Deserialize<List<string>>(json!) ?? [];
            if (!graph.TryGetValue(c, out var set)) graph[c] = set = new HashSet<string>(StringComparer.Ordinal);
            set.UnionWith(refs);
        }
        return graph;
    }

    /// <summary>
    /// For an expression that is not itself a formula (a rule condition, LD-060): the first reference cycle reachable from the formulas it calls,
    /// as a path X → … → X (the same depth-first search as <see cref="EnsureNoCycleAsync"/>), or null when every reachable formula is acyclic.
    /// </summary>
    internal static List<string>? FindReachableCycle(IReadOnlyDictionary<string, HashSet<string>> graph, IEnumerable<string> roots)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>(roots);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (!seen.Add(node)) continue;
            if (FindPath(graph, node) is { } path) return path;
            if (graph.TryGetValue(node, out var next)) foreach (var n in next) queue.Enqueue(n);
        }
        return null;
    }

    /// <summary>A path code → … → code, or null.</summary>
    internal static List<string>? FindPath(IReadOnlyDictionary<string, HashSet<string>> graph, string code)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        List<string>? Dfs(string node, List<string> path)
        {
            if (!graph.TryGetValue(node, out var next)) return null;
            foreach (var n in next)
            {
                if (n == code) return [.. path, n];
                if (!visited.Add(n)) continue;
                var found = Dfs(n, [.. path, n]);
                if (found is not null) return found;
            }
            return null;
        }
        return Dfs(code, [code]);
    }

    /// <summary>
    /// Evaluates. <paramref name="candidates"/> are tried in order: the first whose application condition holds is used (none ⇒ FORMULA_NOT_APPLICABLE).
    /// Nested FORMULA() references resolve to the approved version for the same date and scope (draft versions are never called).
    /// </summary>
    internal async Task<EvalOutcome> RunAsync(IReadOnlyList<(VersionRow? Row, CompiledFormula Compiled)> candidates, DateOnly asOf, long? legalEntityId,
        long? projectId, IReadOnlyDictionary<string, object?> inputs, IReadOnlyDictionary<string, long>? entityRefs, TypeEnvironment env,
        IReadOnlyList<VariableRow> variables, Action<IReadOnlyCollection<VariableRow>>? checkAccess, CancellationToken ct, bool evaluateEvenIfNotApplicable = false,
        IReadOnlyDictionary<string, object?>? systemValues = null, IReadOnlyDictionary<string, FormulaInputValue>? fixedValues = null)
    {
        // Nested formulas: breadth-first over references (cycles are left to the interpreter, which reports the path).
        var nested = new Dictionary<string, CompiledFormula?>(StringComparer.Ordinal);
        var queue = new Queue<string>(candidates.SelectMany(c => References(c.Compiled)));
        while (queue.Count > 0)
        {
            var code = queue.Dequeue();
            if (nested.ContainsKey(code) || candidates.Any(c => c.Compiled.Code == code)) continue;
            if (nested.Count >= MaxNestedFormulas)
                throw new BusinessRuleException("FORMULA_TOO_COMPLEX", $"Công thức gọi quá {MaxNestedFormulas} công thức khác.");
            var row = (await CandidatesAsync(code, asOf, legalEntityId, projectId)).FirstOrDefault();
            var compiled = row is null ? null : CompileOrThrow(row, env);
            nested[code] = compiled;
            if (compiled is not null) foreach (var r in References(compiled)) queue.Enqueue(r);
        }

        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in candidates.Select(c => c.Compiled).Concat(nested.Values.OfType<CompiledFormula>())) used.UnionWith(VariablesOf(f));
        var byCode = variables.ToDictionary(v => v.VariableCode, StringComparer.Ordinal);
        var usedRows = used.Where(byCode.ContainsKey).Select(c => byCode[c]).ToList();
        checkAccess?.Invoke(usedRows);
        var values = await ResolveValuesAsync(usedRows, inputs, entityRefs, systemValues, asOf, ct);
        // Values typed by the caller outside the dictionary (extension point fields of a rule condition, LD-060) – they shadow a dictionary
        // variable of the same code.
        foreach (var (k, v) in fixedValues ?? new Dictionary<string, FormulaInputValue>()) values[k] = v;

        var interpreter = new Interpreter(values.ToDictionary(kv => kv.Key, kv => kv.Value.Value, StringComparer.Ordinal), asOf,
            code => nested.GetValueOrDefault(code) ?? candidates.Select(c => c.Compiled).FirstOrDefault(c => c.Code == code));
        try
        {
            foreach (var (row, compiled) in candidates)
            {
                var applies = interpreter.Applies(compiled);
                if (!applies && !evaluateEvenIfNotApplicable) continue;
                var value = interpreter.Run(compiled);
                return new EvalOutcome(compiled, row, applies, value, values, nested.Values.OfType<CompiledFormula>().ToList(), interpreter.Trace,
                    interpreter.TraceTruncated, interpreter.Steps);
            }
        }
        catch (FormulaRuntimeException e)
        {
            throw Runtime(e);
        }
        throw new BusinessRuleException("FORMULA_NOT_APPLICABLE",
            $"Điều kiện áp dụng của công thức {candidates[0].Compiled.Code} không thỏa với dữ liệu này.");
    }

    internal static BusinessRuleException Runtime(FormulaRuntimeException e) =>
        new(e.Code, e.Message, new Dictionary<string, string[]>
        {
            ["formula"] = [e.FormulaCode ?? ""], ["position"] = [e.Position.ToString()], ["length"] = [e.Length.ToString()],
        });

    private async Task<Dictionary<string, FormulaInputValue>> ResolveValuesAsync(IReadOnlyList<VariableRow> used, IReadOnlyDictionary<string, object?> inputs,
        IReadOnlyDictionary<string, long>? entityRefs, IReadOnlyDictionary<string, object?>? systemValues, DateOnly asOf, CancellationToken ct)
    {
        var result = new Dictionary<string, FormulaInputValue>(StringComparer.Ordinal);
        var errors = new Dictionary<string, string[]>();
        // System fields: values the calling module computed (ADR-092) first, then per entity, one call per source and entity.
        var system = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (k, v) in systemValues ?? new Dictionary<string, object?>())
            if (used.Any(u => u.SourceType == "SYSTEM" && u.SystemFieldKey == k)) system[k] = v;
        var wanted = used.Where(v => v.SourceType == "SYSTEM" && !inputs.ContainsKey(v.VariableCode) && v.SystemFieldKey is not null
                                     && !system.ContainsKey(v.SystemFieldKey)).ToList();
        foreach (var group in wanted.GroupBy(v => v.SystemFieldKey!.Split('.')[0]))
        {
            if (entityRefs is null || !entityRefs.TryGetValue(group.Key, out var entityId)) continue;
            var keys = group.Select(v => v.SystemFieldKey!).Distinct().ToList();
            foreach (var source in fieldSources.Where(s => s.Fields.Any(f => keys.Contains(f.Key))))
            {
                var mine = keys.Where(k => source.Fields.Any(f => f.Key == k)).ToList();
                // ADR-094 (BQ-204): values as of the calculation date (names of administrative units, money collected to date …).
                foreach (var (k, val) in await source.ResolveAsync(group.Key, entityId, mine, asOf, ct)) system[k] = val;
            }
        }
        foreach (var v in used)
        {
            object? raw;
            string origin;
            if (inputs.TryGetValue(v.VariableCode, out raw) && raw is not null) origin = "INPUT";
            else if (v.SystemFieldKey is not null && system.TryGetValue(v.SystemFieldKey, out raw) && raw is not null) origin = "SYSTEM";
            else if (v.DefaultValue is not null) { raw = v.DefaultValue; origin = "DEFAULT"; }
            else
            {
                if (v.IsRequired) errors[$"inputs.{v.VariableCode}"] = [$"Bắt buộc nhập {v.Name} ({v.VariableCode})."];
                result[v.VariableCode] = new FormulaInputValue(v.DataType, null, "NULL");
                continue;
            }
            if (!FTypes.TryCoerce(raw, v.Type, out var value, out var why))
            {
                errors[$"inputs.{v.VariableCode}"] = [$"{v.Name}: {why}"];
                continue;
            }
            if (value is string s && v.AllowedValues is { Count: > 0 } allowed && !allowed.Contains(s))
            {
                errors[$"inputs.{v.VariableCode}"] = [$"{v.Name}: giá trị phải là một trong {string.Join(", ", allowed)}."];
                continue;
            }
            result[v.VariableCode] = new FormulaInputValue(v.DataType, value, origin);
        }
        if (errors.Count > 0)
        {
            if (errors.Values.All(m => m[0].StartsWith("Bắt buộc", StringComparison.Ordinal)))
                throw new BusinessRuleException("FORMULA_INPUT_MISSING", "Thiếu giá trị của biến bắt buộc.", errors);
            throw new ValidationException("Giá trị đầu vào không hợp lệ.", errors);
        }
        return result;
    }

    internal static IEnumerable<string> References(CompiledFormula f) => Walk(f.Ast).Concat(f.Condition is null ? [] : Walk(f.Condition))
        .OfType<FormulaRefNode>().Select(r => r.Code).Distinct();

    internal static IEnumerable<string> VariablesOf(CompiledFormula f) => Walk(f.Ast).Concat(f.Condition is null ? [] : Walk(f.Condition))
        .OfType<VarNode>().Select(v => v.Name).Where(n => n != TypeEnvironment.AsOfDate).Distinct();

    internal static IEnumerable<Node> Walk(Node n)
    {
        yield return n;
        IEnumerable<Node> children = n switch
        {
            UnaryNode u => [u.Operand],
            PercentNode p => [p.Operand],
            BinaryNode b => [b.Left, b.Right],
            CallNode c => c.Args,
            _ => [],
        };
        foreach (var c in children)
            foreach (var x in Walk(c)) yield return x;
    }
}
