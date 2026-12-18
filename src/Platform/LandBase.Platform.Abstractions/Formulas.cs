namespace LandBase.Platform.Abstractions;

/// <summary>
/// Dynamic formula engine (ADR-091) – the contract other modules call. A formula is configured and approved by the tenant (core.Formula /
/// core.FormulaVersion); no price, tax, land fee, discount or allocation formula exists in code. The engine picks the APPROVED version of the
/// formula code effective on <see cref="FormulaEvaluationRequest.AsOf"/> for the most specific scope (project, then legal entity, then the whole
/// tenant) whose application condition holds, evaluates it with a safe interpreter (no eval, no SQL) and – when a source document is given –
/// stores an immutable evaluation snapshot (expression text, inputs, outputs, step trace) so the result stays reproducible after the formula
/// changes. Callers check their own permissions; the engine checks none (the simulator API does).
/// </summary>
public interface IFormulaEngine
{
    /// <summary>
    /// Evaluates the approved version. Throws <c>FORMULA_NOT_CONFIGURED</c> (422) when no approved version is effective for the scope and date,
    /// <c>FORMULA_NOT_APPLICABLE</c> when none of their application conditions holds, <c>FORMULA_INPUT_MISSING</c> for a required variable
    /// without value, and runtime codes such as <c>FORMULA_DIVIDE_BY_ZERO</c>. Must run inside the caller's transaction when a snapshot is stored.
    /// </summary>
    Task<FormulaResult> EvaluateAsync(FormulaEvaluationRequest request, CancellationToken ct = default);
}

/// <param name="Inputs">Variable code → value (decimal / int / long / DateOnly / bool / string / null). Variables bound to a system field are
/// read from <paramref name="EntityRefs"/> when not given here; a variable's default applies last.</param>
/// <param name="EntityRefs">Entity type → id for system fields, e.g. {"PROPERTY": 12, "PAYMENT_PLAN": 4}.</param>
/// <param name="SourceType">Business document that uses the result (e.g. "sal.Quotation"); with <paramref name="SourceId"/> a snapshot is stored.</param>
public sealed record FormulaEvaluationRequest(
    string FormulaCode,
    DateOnly AsOf,
    IReadOnlyDictionary<string, object?> Inputs,
    long? LegalEntityId = null,
    long? ProjectId = null,
    IReadOnlyDictionary<string, long>? EntityRefs = null,
    string? SourceType = null,
    long? SourceId = null);

/// <summary>One evaluated step of the trace (depth &gt; 0 inside a nested FORMULA() call).</summary>
public sealed record FormulaTraceStep(int Depth, string FormulaCode, int Position, int Length, string Text, string Kind, string Type, string? Value);

/// <summary>A variable value as used: origin INPUT, SYSTEM (system field), DEFAULT or NULL (optional and absent).</summary>
public sealed record FormulaInputValue(string Type, object? Value, string Origin);

/// <param name="Value">decimal for DECIMAL / INTEGER, DateOnly, bool or string; null only for a null result.</param>
/// <param name="SnapshotId">core.FormulaEvaluation id when a snapshot was stored.</param>
public sealed record FormulaResult(
    string FormulaCode,
    long VersionId,
    int VersionNo,
    string ResultType,
    object? Value,
    long? SnapshotId,
    IReadOnlyDictionary<string, FormulaInputValue> Inputs,
    IReadOnlyList<FormulaTraceStep> Trace)
{
    public decimal DecimalValue => Value is decimal d ? d
        : throw new LandBase.SharedKernel.BusinessRuleException("FORMULA_RESULT_TYPE_MISMATCH", $"Công thức {FormulaCode} không trả về số.");
}

/// <summary>A data field a module offers to formula variables (data source SYSTEM). Declared in code – never free SQL.</summary>
/// <param name="Key">"{ENTITY}.{FIELD}" in UPPER_SNAKE_CASE, e.g. PROPERTY.NET_AREA_M2.</param>
/// <param name="DataType">DECIMAL, INTEGER, DATE, BOOLEAN or STRING.</param>
public sealed record FormulaSystemField(string Key, string EntityType, string Label, string DataType, string? Unit, string OwnerModule);

/// <summary>
/// Whitelisted resolver of system fields, implemented by the module owning the data (it reads its own schema with the caller's row-level security).
/// </summary>
public interface IFormulaFieldSource
{
    IReadOnlyList<FormulaSystemField> Fields { get; }

    /// <summary>Values of the requested keys (all of this source's entity type) for one entity; an unknown entity returns an empty map.</summary>
    Task<IReadOnlyDictionary<string, object?>> ResolveAsync(string entityType, long entityId, IReadOnlyCollection<string> keys,
        CancellationToken ct = default);
}
