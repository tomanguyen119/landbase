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
/// <param name="SystemValues">Values of system fields the calling module computed for this evaluation (system field key → value, ADR-092), e.g.
/// QUOTE.POLICY_NET_PRICE_EX_VAT of a quotation being priced. They take the place of the field source for these keys and are stored in the
/// snapshot with origin SYSTEM; an explicit input of the variable still wins.</param>
public sealed record FormulaEvaluationRequest(
    string FormulaCode,
    DateOnly AsOf,
    IReadOnlyDictionary<string, object?> Inputs,
    long? LegalEntityId = null,
    long? ProjectId = null,
    IReadOnlyDictionary<string, long>? EntityRefs = null,
    string? SourceType = null,
    long? SourceId = null,
    IReadOnlyDictionary<string, object?>? SystemValues = null);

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

    /// <summary>
    /// ADR-094 (BQ-204): values as of the formula's calculation date (<see cref="FormulaEvaluationRequest.AsOf"/>) – the engine always calls this
    /// overload. A source whose values do not depend on the date keeps the default (today's values); a source with dated data (the name of an
    /// administrative unit, money collected to date) overrides it.
    /// </summary>
    Task<IReadOnlyDictionary<string, object?>> ResolveAsync(string entityType, long entityId, IReadOnlyCollection<string> keys, DateOnly asOf,
        CancellationToken ct = default) => ResolveAsync(entityType, entityId, keys, ct);
}

/// <summary>A formula as other modules may reference it (ADR-092): code, name, group, result type and whether it is active.</summary>
/// <param name="ApprovedVersionNo">The approved version the engine would pick for the scope and date asked, null when none.</param>
public sealed record FormulaReference(string Code, string Name, string GroupCode, string ResultType, bool IsActive, int? ApprovedVersionNo);

/// <summary>
/// Read side of the formula catalogue for modules that store a formula code (ADR-092: the price formula of a payment method). No permission check:
/// the caller checks its own operation; row-level security keeps it to the tenant. Scope = a version without scope, or scoped to the legal entity /
/// project given.
/// </summary>
public interface IFormulaDirectory
{
    /// <summary>The formula with that code when at least one of its versions (draft, pending or approved – not expired) is visible to the scope;
    /// <see cref="FormulaReference.ApprovedVersionNo"/> is the version effective on <paramref name="asOf"/>. Null otherwise.</summary>
    Task<FormulaReference?> FindAsync(string code, long legalEntityId, long? projectId, DateOnly asOf, CancellationToken ct = default);

    /// <summary>Active formulas of the group visible to the scope, by code.</summary>
    Task<IReadOnlyList<FormulaReference>> ListAsync(string groupCode, long legalEntityId, long? projectId, DateOnly asOf, CancellationToken ct = default);
}

/// <summary>A place where a formula is in use (ADR-094, BQ-202), e.g. an approved payment method naming it as its price formula.</summary>
public sealed record FormulaUsage(string Kind, string Reference, string Description, long? LegalEntityId, long? ProjectId);

/// <summary>A formula version just confirmed or retired (ADR-094), told to the modules inside the same transaction.</summary>
/// <param name="Action">CONFIRMED or RETIRED.</param>
/// <param name="RetireFrom">RETIRED: the first day the version no longer applies.</param>
public sealed record FormulaVersionChange(string Action, string FormulaCode, string FormulaName, string GroupCode, long VersionId, int VersionNo,
    long? ScopeLegalEntityId, long? ScopeProjectId, DateOnly EffectiveFrom, DateOnly? EffectiveTo, long ActorUserId, string? Reason, DateOnly? RetireFrom);

/// <summary>
/// Implemented by a module that references formulas by code (ADR-094): where a formula is in use – retiring a version without a successor
/// covering those uses is refused (FORMULA_RETIRE_IN_USE) – and what to do when a version is confirmed or retired (e.g. notify the sales
/// director of a new price formula). The platform never reads the module's tables.
/// </summary>
public interface IFormulaUsageSource
{
    /// <summary>Uses of the formula still active on or after <paramref name="from"/> within the scope (null = the whole tenant / legal entity).</summary>
    Task<IReadOnlyList<FormulaUsage>> UsagesAsync(string formulaCode, long? scopeLegalEntityId, long? scopeProjectId, DateOnly from,
        CancellationToken ct = default);

    /// <summary>Called in the transaction of the confirmation / retirement.</summary>
    Task OnVersionChangedAsync(FormulaVersionChange change, CancellationToken ct = default);
}
