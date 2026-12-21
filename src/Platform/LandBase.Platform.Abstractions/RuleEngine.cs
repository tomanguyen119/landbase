using System.Text.RegularExpressions;

namespace LandBase.Platform.Abstractions;

// =====================================================================================================================================
// Business Rule Engine (LD-060, ADR-123). Not a fourth engine: an extension point asks for the tenant's configured rule set, whose
// conditions are formula-language expressions (Formula engine), whose scope / effective date / version / approval are those of a business
// rule (core.BusinessRule*, RuleResolver) and whose REQUIRE_APPROVAL action names a workflow the caller starts (Workflow engine).
// =====================================================================================================================================

/// <summary>An input a module passes to the engine at an extension point; rule conditions use it by <see cref="Code"/> as a variable.</summary>
/// <param name="DataType">DECIMAL, INTEGER, DATE, BOOLEAN, STRING or DATETIME (an instant, given to conditions as an ISO-8601 text in
/// Vietnam time, e.g. for <c>ISBUSINESSHOURS(OCCURRED_AT)</c>).</param>
public sealed record ExtensionPointField(string Code, string DataType, string Label, bool Required = false);

/// <summary>
/// A place where core code asks the rule engine before an action (LD-060), e.g. SAL.HOLD.CREATE. Declared in code by the owning module; the
/// tenant configures a rule set for it (business rule <see cref="RuleCode"/>, versioned and approved through workflow BUSINESS_RULE).
/// </summary>
/// <param name="Code">MODULE.OBJECT.ACTION in upper case, e.g. SAL.DEPOSIT.CREATE.</param>
/// <param name="Category">Business rule category (variant of the BUSINESS_RULE approval workflow): SALES, ACCOUNTING…</param>
/// <param name="FailClosedWorkflowCode">Workflow code returned with REQUIRE_APPROVAL when the engine cannot evaluate (fail-closed, never ALLOW).</param>
public sealed record ExtensionPointDefinition(string Code, string OwnerModule, string Category, string Name, string Description,
    IReadOnlyList<ExtensionPointField> Fields, string FailClosedWorkflowCode, string AllowedScopes = "LEGAL_ENTITY,PROJECT,PROPERTY_TYPE,TRANSACTION_KIND")
{
    /// <summary>Business rule code holding the point's rule sets: "BRE." + point code.</summary>
    public string RuleCode => ExtensionPoints.RuleCodePrefix + Code;
}

/// <summary>Registration of extension points (implemented by <see cref="ModuleRegistry"/>). Registering a point also registers its rule definition.</summary>
public interface IExtensionPointRegistry
{
    void AddExtensionPoint(ExtensionPointDefinition point);
    IReadOnlyCollection<ExtensionPointDefinition> ExtensionPoints { get; }
    ExtensionPointDefinition? FindExtensionPoint(string code);
}

public static partial class ExtensionPoints
{
    public const string RuleCodePrefix = "BRE.";

    /// <summary>Instant of the operation, added to every point: given by the caller or the evaluation time.</summary>
    public const string OccurredAt = "OCCURRED_AT";

    public static readonly IReadOnlyList<string> FieldTypes = ["DECIMAL", "INTEGER", "DATE", "BOOLEAN", "STRING", "DATETIME"];

    public static bool IsValidCode(string? code) => code is not null && PointCode().IsMatch(code);
    public static bool IsValidFieldCode(string? code) => code is not null && FieldCode().IsMatch(code);
    public static bool IsValidWorkflowCode(string? code) => code is not null && WorkflowCode().IsMatch(code);

    /// <summary>JSON schema of a rule set value (validated like every business rule value, then checked semantically by the engine).</summary>
    public const string RuleSetSchemaJson = """
        {"type":"object","required":["rules"],"additionalProperties":false,
         "properties":{"rules":{"type":"array","minItems":1,"maxItems":50,"items":{"$ref":"#/$defs/rule"}}},
         "$defs":{
          "rule":{"type":"object","required":["code","when","then"],"additionalProperties":false,
            "properties":{"code":{"type":"string","pattern":"^[A-Z][A-Z0-9_]{1,49}$"},"name":{"type":"string","maxLength":255},
              "priority":{"type":"integer","minimum":0,"maximum":1000},"when":{"type":"string","minLength":1,"maxLength":4000},
              "then":{"$ref":"#/$defs/action"},"else":{"$ref":"#/$defs/action"}}},
          "action":{"type":"object","required":["type"],"additionalProperties":false,
            "properties":{"type":{"enum":["ALLOW","WARN","REQUIRE_APPROVAL","BLOCK"]},"code":{"type":"string","maxLength":100},
              "message":{"type":"string","maxLength":1000},"workflowCode":{"type":"string","maxLength":50}}}}}
        """;

    [GeneratedRegex("^[A-Z]{2,5}(\\.[A-Z][A-Z0-9_]{0,29}){1,3}$")]
    private static partial Regex PointCode();

    [GeneratedRegex("^[A-Z][A-Z0-9_]{1,49}$")]
    private static partial Regex FieldCode();

    [GeneratedRegex("^[A-Z][A-Z0-9_]{1,49}$")]
    private static partial Regex WorkflowCode();
}

/// <summary>The closed action set of a rule (LD-060), from the least to the most strict.</summary>
public static class RuleActionTypes
{
    public const string Allow = "ALLOW";
    public const string Warn = "WARN";
    public const string RequireApproval = "REQUIRE_APPROVAL";
    public const string Block = "BLOCK";

    public static readonly IReadOnlyList<string> All = [Allow, Warn, RequireApproval, Block];

    /// <summary>BLOCK 3 &gt; REQUIRE_APPROVAL 2 &gt; WARN 1 &gt; ALLOW 0; anything else is unknown (-1).</summary>
    public static int Severity(string type) => type switch { Allow => 0, Warn => 1, RequireApproval => 2, Block => 3, _ => -1 };
}

/// <summary>
/// What a rule tells the caller. Data only: an action never calls the engine, starts a workflow or creates a document by itself – the calling
/// module reads it (BLOCK: refuse with <see cref="Code"/>; REQUIRE_APPROVAL: submit its document to <see cref="WorkflowCode"/>; WARN: show
/// <see cref="Message"/>).
/// </summary>
public sealed record RuleAction(string Type, string? Code = null, string? Message = null, string? WorkflowCode = null)
{
    public static readonly RuleAction Allow = new(RuleActionTypes.Allow);
    public static RuleAction Warn(string message) => new(RuleActionTypes.Warn, Message: message);
    public static RuleAction RequireApproval(string workflowCode, string? message = null) => new(RuleActionTypes.RequireApproval, Message: message, WorkflowCode: workflowCode);
    public static RuleAction Block(string code, string message) => new(RuleActionTypes.Block, code, message);
    public int Severity => RuleActionTypes.Severity(Type);
}

/// <param name="Scope">Scope of the transaction: the most specific approved rule set wins (project 8, property type 4, transaction kind 2, legal entity 1).</param>
/// <param name="BusinessDate">Transaction date: the rule set effective on this date applies (a later version never applies to it – LD-061).</param>
/// <param name="OccurredAt">Instant of the operation for OCCURRED_AT (default: now).</param>
/// <param name="EntityType">Document asked about, stored in the evaluation log when known.</param>
public sealed record RuleEngineContext(RuleScope Scope, DateOnly BusinessDate, DateTimeOffset? OccurredAt = null, string? EntityType = null,
    long? EntityId = null);

/// <summary>Result of one rule: the condition value (null when it could not be evaluated) and the action it produced.</summary>
public sealed record RuleOutcome(string RuleCode, string? Name, int Priority, bool? ConditionValue, RuleAction Action, string? ErrorCode = null,
    string? ErrorMessage = null);

/// <summary>
/// Combined decision at an extension point: the strictest action of all rules (ties: higher Priority, then rule code). <see cref="FailClosed"/>
/// marks a decision forced to REQUIRE_APPROVAL because something could not be evaluated. <see cref="EvaluationId"/> is the append-only log row.
/// </summary>
public sealed record RuleDecision(string ExtensionPoint, RuleAction Action, string? DecidingRule, long? VersionId, int? VersionNo, bool FailClosed,
    string? ErrorCode, string? ErrorMessage, IReadOnlyList<RuleOutcome> Rules, long? EvaluationId = null)
{
    /// <summary>ALLOW or WARN: the operation may proceed without approval.</summary>
    public bool MayProceed => Action.Type is RuleActionTypes.Allow or RuleActionTypes.Warn;
}

/// <summary>
/// The rule engine (LD-060). Core rules run first in the caller and cannot be relaxed by configuration; the engine only adds WARN /
/// REQUIRE_APPROVAL / BLOCK on top. Never fails open: an error yields REQUIRE_APPROVAL. Every call appends one row to the evaluation log.
/// Must run inside the caller's transaction when the caller has one.
/// </summary>
public interface IRuleEngine
{
    /// <param name="inputs">Field code → value (decimal / int / long / double / DateOnly / DateTime / DateTimeOffset / bool / string / null).</param>
    Task<RuleDecision> EvaluateAsync(string extensionPoint, IReadOnlyDictionary<string, object?> inputs, RuleEngineContext context,
        CancellationToken ct = default);
}

/// <summary>A variable a boolean condition may use besides the tenant's formula dictionary (e.g. an extension point field).</summary>
public sealed record FormulaConditionVariable(string Code, string DataType);

public sealed record FormulaConditionDiagnostic(string Code, string Message, int Position, int Length);

/// <summary>Static check of a condition: syntax, types, declared variables, known formulas and no FORMULA() reference cycle.</summary>
public sealed record FormulaConditionCheck(IReadOnlyList<FormulaConditionDiagnostic> Errors, IReadOnlyList<string> FormulaReferences)
{
    public bool Ok => Errors.Count == 0;
}

/// <summary>Value of a condition with the inputs used, the step trace and the nested formula versions called ("CODE#versionNo").</summary>
public sealed record FormulaConditionResult(bool Value, IReadOnlyDictionary<string, FormulaInputValue> Inputs, IReadOnlyList<FormulaTraceStep> Trace,
    IReadOnlyList<string> NestedFormulas);

/// <summary>
/// Boolean conditions in the formula language (ADR-091) for other platform services (the rule engine). FORMULA("X") calls resolve to the approved
/// version of X for the date and scope, exactly as in the formula engine. No permission check (the caller checks its own operation).
/// </summary>
public interface IFormulaConditionEvaluator
{
    Task<FormulaConditionCheck> CheckAsync(string condition, IReadOnlyList<FormulaConditionVariable> variables, CancellationToken ct = default);

    /// <summary>Throws BusinessRuleException (invalid condition, missing / invalid input, runtime error such as FORMULA_DIVIDE_BY_ZERO).</summary>
    Task<FormulaConditionResult> EvaluateAsync(string condition, IReadOnlyList<FormulaConditionVariable> variables,
        IReadOnlyDictionary<string, object?> values, DateOnly asOf, long? legalEntityId, long? projectId, CancellationToken ct = default);
}
