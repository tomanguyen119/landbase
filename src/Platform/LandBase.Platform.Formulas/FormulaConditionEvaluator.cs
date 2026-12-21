using LandBase.Platform.Abstractions;
using LandBase.Platform.Formulas.Engine;
using LandBase.SharedKernel;

namespace LandBase.Platform.Formulas;

/// <summary>
/// <see cref="IFormulaConditionEvaluator"/> (LD-060): a boolean expression of the formula language checked and run with the same parser, type
/// checker, interpreter, limits and FORMULA() resolution as a formula version. Extra variables (extension point fields) are typed by the caller
/// and shadow a dictionary variable of the same code; DATETIME fields are given to the expression as ISO-8601 text in Vietnam time.
/// </summary>
public sealed class FormulaConditionEvaluator(FormulaStore store) : IFormulaConditionEvaluator
{
    /// <summary>Pseudo formula code of a condition (not a valid formula code, so no formula can call it).</summary>
    private const string ConditionCode = "#CONDITION";

    public async Task<FormulaConditionCheck> CheckAsync(string condition, IReadOnlyList<FormulaConditionVariable> variables, CancellationToken ct = default)
    {
        var (env, _) = await store.EnvironmentAsync(activeOnly: true);
        var compiled = Compile(condition, variables, env);
        var errors = compiled.ExpressionErrors.Concat(compiled.ConditionErrors)
            .Select(d => new FormulaConditionDiagnostic(d.Code, d.Message, d.Position, d.Length)).ToList();
        var refs = compiled.Formulas.OrderBy(x => x, StringComparer.Ordinal).ToList();
        if (refs.Count > 0 && FormulaStore.FindReachableCycle(await store.ReferenceGraphAsync(), refs) is { } path)
            errors.Add(new FormulaConditionDiagnostic("FORMULA_CYCLE", $"Tham chiếu vòng giữa các công thức: {string.Join(" → ", path)}.", 0,
                (condition ?? "").Length));
        return new FormulaConditionCheck(errors, refs);
    }

    public async Task<FormulaConditionResult> EvaluateAsync(string condition, IReadOnlyList<FormulaConditionVariable> variables,
        IReadOnlyDictionary<string, object?> values, DateOnly asOf, long? legalEntityId, long? projectId, CancellationToken ct = default)
    {
        var (env, dictionary) = await store.EnvironmentAsync(activeOnly: false);
        var compiled = Compile(condition, variables, env);
        if (compiled.Formula is null)
        {
            var first = compiled.ExpressionErrors.Concat(compiled.ConditionErrors).First();
            throw new BusinessRuleException("RULE_CONDITION_INVALID", $"Điều kiện không hợp lệ: {first.Message}",
                new Dictionary<string, string[]> { ["code"] = [first.Code], ["position"] = [first.Position.ToString()] });
        }

        var upper = values.ToDictionary(kv => kv.Key.Trim().ToUpperInvariant(), kv => kv.Value, StringComparer.Ordinal);
        var fixedValues = new Dictionary<string, FormulaInputValue>(StringComparer.Ordinal);
        var errors = new Dictionary<string, string[]>();
        foreach (var v in variables)
        {
            upper.TryGetValue(v.Code, out var raw);
            if (!TryCoerce(raw, v.DataType, out var value, out var why)) { errors[$"inputs.{v.Code}"] = [$"{v.Code}: {why}"]; continue; }
            fixedValues[v.Code] = new FormulaInputValue(v.DataType, value, value is null ? "NULL" : "INPUT");
        }
        if (errors.Count > 0) throw new ValidationException("Giá trị đầu vào không hợp lệ.", errors);

        // Dictionary variables used by nested formulas take their value from the same inputs (by code), then system fields / defaults.
        var shadowed = variables.Select(v => v.Code).ToHashSet(StringComparer.Ordinal);
        var outcome = await store.RunAsync([(null, compiled.Formula)], asOf, legalEntityId, projectId,
            upper.Where(kv => !shadowed.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal), null, env,
            dictionary.Where(d => !shadowed.Contains(d.VariableCode)).ToList(), null, ct, fixedValues: fixedValues);
        if (outcome.Value is not bool b)
            throw new BusinessRuleException("RULE_CONDITION_INVALID", "Điều kiện không trả về đúng/sai.");
        return new FormulaConditionResult(b, outcome.Inputs, outcome.Trace, outcome.Nested.Select(n => $"{n.Code}#{n.VersionNo}").ToList());
    }

    internal static CompileResult Compile(string? condition, IReadOnlyList<FormulaConditionVariable> variables, TypeEnvironment env)
    {
        var vars = env.Variables.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        foreach (var v in variables) vars[v.Code.Trim().ToUpperInvariant()] = FormulaType(v.DataType);
        return FormulaCompiler.Compile(ConditionCode, 0, 0, condition, null, FType.Boolean, null, null, new TypeEnvironment(vars, env.Formulas));
    }

    /// <summary>DATETIME is carried as text (ISO-8601, Vietnam time); the other types are the formula types.</summary>
    public static FType FormulaType(string dataType) => dataType == "DATETIME" ? FType.String : FTypes.Parse(dataType);

    public static bool TryCoerce(object? raw, string dataType, out object? value, out string? error)
    {
        if (dataType == "DATETIME")
        {
            value = null;
            error = null;
            if (BusinessHours.TryNormalize(raw, out var text)) { value = text; return true; }
            error = "Thời điểm phải theo ISO-8601, vd. 2027-01-04T09:30:00+07:00.";
            return false;
        }
        return FTypes.TryCoerce(raw, FTypes.Parse(dataType), out value, out error);
    }
}
